using System.Collections.Immutable;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;

using Dapr.Client;

using CommunityToolkit.Aspire.Hosting.Dapr;

using Hexalith.EventStore.Client.Processes;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Effects;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Reminders;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.Server.Actors;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.Ports;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Projections;

using NSubstitute;

using Shouldly;

namespace Hexalith.Works.IntegrationTests;

/// <summary>Real SDK recovery with separate Platform Registry and fixture authority paths.</summary>
[Collection(WorksAppHostTestCollection.Name)]
public sealed class WorksSdkRecoveryPipelineSmokeTests
{
    private static readonly JsonSerializerOptions LifecycleSnapshotJson =
        new(JsonSerializerDefaults.Web) { RespectRequiredConstructorParameters = true };

    /// <summary>A delayed clear sampled before or at settlement cannot satisfy the phase, even when received afterward.</summary>
    [Fact]
    public void AlertClearRequiresAnExporterObservationStrictlyAfterSettlement()
    {
        DateTimeOffset settledAt = DateTimeOffset.UnixEpoch.AddDays(1);
        ulong settledNanoseconds = checked((ulong)(settledAt - DateTimeOffset.UnixEpoch).Ticks * 100UL);
        var fresh = new WorksPlatformMetricPoint("eventstore.domain.recovery.alert", 0, null, settledNanoseconds + 100, settledAt.AddSeconds(1));
        IsAlertClearAfter(fresh, settledAt).ShouldBeTrue();
        IsAlertClearAfter(fresh with { UnixTimeNanoseconds = settledNanoseconds - 100 }, settledAt).ShouldBeFalse();
        IsAlertClearAfter(fresh with { UnixTimeNanoseconds = settledNanoseconds }, settledAt).ShouldBeFalse();
        IsAlertClearAfter(fresh with { ReceivedAt = settledAt }, settledAt).ShouldBeFalse();
        IsAlertClearAfter(fresh with { Value = 1 }, settledAt).ShouldBeFalse();
        IsAlertClearAfter(fresh with { Name = "eventstore.domain.recovery.ready" }, settledAt).ShouldBeFalse();
    }

    /// <summary>Requires both exporter observation and collector receipt to follow the phase's settlement.</summary>
    private static bool IsAlertClearAfter(WorksPlatformMetricPoint point, DateTimeOffset settledAt)
        => point.Name == "eventstore.domain.recovery.alert" && point.Value == 0 && point.ReceivedAt > settledAt
            && point.UnixTimeNanoseconds > checked((ulong)(settledAt - DateTimeOffset.UnixEpoch).Ticks * 100UL);

    /// <summary>A restart can proceed only after every lifecycle snapshot is idle and at least one has a persisted revision.</summary>
    /// <param name="status">The snapshot response for the second source.</param>
    /// <param name="revision">The second source's SDK revision.</param>
    /// <param name="phase">The second source's SDK phase.</param>
    /// <param name="expected">Whether the observation counts as idle.</param>
    [Theory]
    [InlineData(HttpStatusCode.OK, 0, ProjectionLifecyclePhase.Idle, false)]
    [InlineData(HttpStatusCode.OK, 2, ProjectionLifecyclePhase.Idle, true)]
    [InlineData(HttpStatusCode.OK, 2, ProjectionLifecyclePhase.Delivering, false)]
    [InlineData(HttpStatusCode.OK, 2, ProjectionLifecyclePhase.Erasing, false)]
    [InlineData(HttpStatusCode.ServiceUnavailable, 2, ProjectionLifecyclePhase.Idle, false)]
    public async Task NamedProjectionLifecyclePollRequiresPositivePersistedEvidence(
        HttpStatusCode status, long revision, ProjectionLifecyclePhase phase, bool expected)
    {
        const string first = "/v1.0/actors/ProjectionLifecycleActor/tenant%3Awork%3Auntouched%3Aworks-runtime-v3/method/ReadSnapshotAsync";
        const string second = "/v1.0/actors/ProjectionLifecycleActor/tenant%3Awork%3Awritten%3Aworks-runtime-v3/method/ReadSnapshotAsync";
        using var client = new HttpClient(new WorksSdkHttpEvidenceHandler((request, _) =>
        {
            request.Method.ShouldBe(HttpMethod.Put);
            HttpResponseMessage response = request.RequestUri!.AbsolutePath switch
            {
                first => new(HttpStatusCode.OK)
                    { Content = JsonContent.Create(new ProjectionLifecycleSnapshot(ProjectionLifecyclePhase.Idle, 0)) },
                second => new(status) { Content = JsonContent.Create(new ProjectionLifecycleSnapshot(phase, revision)) },
                string path => throw new InvalidOperationException($"Unexpected actor invocation: {path}"),
            };
            return Task.FromResult(response);
        })) { BaseAddress = new Uri("http://localhost/") };

        ProcessSource[] sources = [new("tenant", "work", "untouched"), new("tenant", "work", "written")];
        (await IsNamedProjectionLifecycleIdleAsync(client, NamedProjectionActorIds(sources),
            TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBe(expected);
    }

    /// <summary>A store that ignores cancellation cannot hold the retained-plan helper after its linked deadline is cancelled.</summary>
    [Fact]
    public async Task RetainedPlanWaitBoundsNonCooperativeStoreAcquisition()
    {
        var pending = new TaskCompletionSource<ReadModelEntry<ProcessSourceState>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = Substitute.For<IReadModelStore>();
        CancellationToken acquisitionToken = default;
        store.GetAsync<ProcessSourceState>("statestore", Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            acquisitionToken = call.Arg<CancellationToken>();
            entered.SetResult();
            return pending.Task;
        });
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task waiting = WaitForRetainedPlanAsync(store, new ProcessSource("tenant-415", "work", "retained-plan"), 1, cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).ConfigureAwait(true);
        acquisitionToken.ShouldNotBe(cancellation.Token);
        cancellation.Cancel();
        await Should.ThrowAsync<OperationCanceledException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(5))).ConfigureAwait(true);
        acquisitionToken.IsCancellationRequested.ShouldBeTrue();
        pending.Task.IsCompleted.ShouldBeFalse();
    }

    /// <summary>The recovery retry wrapper preserves coordinated projection writes and idempotent batch replay.</summary>
    [Fact]
    public async Task RetryStorePreservesCoordinatedBatchCapability()
    {
        var persisted = new Hexalith.EventStore.Testing.Fakes.InMemoryReadModelStore();
        IReadModelStore store = new OpenCircuitRetryStore(persisted);
        var batch = new ReadModelBatch(new ReadModelBatchScope("statestore", "tenant-415", "work", "batch-item", "proof", "batch-415"),
            [ReadModelBatchOperation.Write("detail", new Dictionary<string, string> { ["value"] = "committed" }, ReadModelBatchConcurrency.CreateOnly),
             ReadModelBatchOperation.Write("index", new Dictionary<string, string> { ["item"] = "batch-item" }, ReadModelBatchConcurrency.CreateOnly)]);
        IReadModelBatchStore batches = store.ShouldBeAssignableTo<IReadModelBatchStore>();
        (await batches.ExecuteAsync(batch, TestContext.Current.CancellationToken).ConfigureAwait(true)).Status.ShouldBe(ReadModelBatchStatus.Completed);
        (await batches.ExecuteAsync(batch, TestContext.Current.CancellationToken).ConfigureAwait(true)).Status.ShouldBe(ReadModelBatchStatus.AlreadyCompleted);
        persisted.Snapshot<Dictionary<string, string>>("statestore", "detail").ShouldNotBeNull()["value"].ShouldBe("committed");
        persisted.Snapshot<Dictionary<string, string>>("statestore", "index").ShouldNotBeNull()["item"].ShouldBe("batch-item");
    }

    /// <summary>Real protected event callbacks persist reminder witnesses and process membership with both periodic writers disabled.</summary>
    [Fact(Explicit = true)]
    public async Task SuccessfulCallbacksRegisterSdkReminderAndProcessWithoutPeriodicRecovery()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        if (await WorksAppHostSmokeHarness.PrerequisiteGapAsync(ct).ConfigureAwait(true) is { } gap)
        {
            Assert.Skip("SDK Redis/Dapr lane cannot run: " + gap);
            return;
        }
        WorksSdkProofRedis isolation = await WorksSdkProofRedis.StartAsync(ct, activateSdkWriter: WorksAppHostSelection.IsPlatform).ConfigureAwait(true);
        await using var cleanup = isolation.ConfigureAwait(false);
        string suffix = Guid.NewGuid().ToString("N")[..10];
        string tenant = "sdk415-callback-" + suffix;
        string item = "work-sdk415-callback-" + suffix;
        string dateItem = "work-sdk415-callback-date-" + suffix;
        using RSA rsa = RSA.Create(2048);
        string key = Convert.ToBase64String(rsa.ExportPkcs8PrivateKey());
        string digestKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        if (WorksAppHostSelection.IsPlatform)
            await isolation.CaptureDevelopmentCatalogProfileAsync(digestKey, ct).ConfigureAwait(true);
        WorksPlatformTelemetryCollector telemetry = WorksAppHostSelection.IsPlatform
            ? await WorksPlatformTelemetryCollector.StartAsync(ct).ConfigureAwait(true) : new WorksPlatformTelemetryCollector();
        await using var telemetryCleanup = telemetry.ConfigureAwait(false);
        // Test-only Parties identity for the delegated Executor query; neither host composes coordinator authority.
        WorksPlatformIdentityFixture identity = await WorksPlatformIdentityFixture.StartAsync(tenant,
            WorksPlatformIdentityFixture.SyntheticExecutorParty, WorksPlatformIdentityFixture.SyntheticExecutorActor, ct).ConfigureAwait(true);
        await using var identityCleanup = identity.ConfigureAwait(false);
        await WorksAppHostSmokeHarness.WithAppHostAsync(ct, async (app, client, _sidecar, token) =>
        {
            DateTimeOffset degradedObservedAt = default;
            if (WorksAppHostSelection.IsPlatform)
            {
                using HttpClient worksReadiness = app.CreateHttpClient("works");
                JsonElement health = await worksReadiness.GetFromJsonAsync<JsonElement>("/ready", token).ConfigureAwait(false);
                degradedObservedAt = DateTimeOffset.UtcNow;
                health.GetProperty("status").GetString().ShouldBe("Degraded", "Disabled periodic recovery must remain readiness-degraded.");
                await EvidenceAsync("periodic-writers-disabled-readiness-degraded", health, token).ConfigureAwait(false);
            }
            using DaprClient dapr = await DaprAsync(app, token, allowDegraded: WorksAppHostSelection.IsPlatform).ConfigureAwait(false);
            var store = new OpenCircuitRetryStore(new DaprReadModelStore(dapr));
            using DaprClient gatewayDapr = await DaprAsync(app, token, "eventstore").ConfigureAwait(false);
            await gatewayDapr.SaveStateAsync("statestore", "projection-delivery-writer-protocol",
                new { schemaVersion = 1, writerProtocolVersion = 2, cutoverCommit = "story415-isolated-callback-fixture", activatedAt = DateTimeOffset.UtcNow },
                cancellationToken: token).ConfigureAwait(false);
            DateTimeOffset due = DateTimeOffset.UtcNow.AddHours(1);
            var expiry = new WorkItemExpirySchedule(due, ReminderIdentityCodec.ComputeScheduleToken(tenant, item, due, 1), 1);
            await WorksAppHostSmokeHarness.SubmitToTerminalAsync(client, tenant, item, nameof(CreateWorkItem),
                new CreateWorkItem(new TenantId(tenant), new WorkItemId(item), "Callback witness", Expiry: expiry), token).ConfigureAwait(false);
            string keyName = "eventstore:reminders:v1:WorksSdkReminderActor:item:" + ReminderIdentityCodec.ComputeActorId(tenant, item);
            JsonObject? witness = null;
            await WaitAsync(async () =>
            {
                witness = (await store.GetAsync<JsonObject>("statestore", keyName, token).ConfigureAwait(false)).Value;
                return witness?["entries"]?.AsArray().Count == 1;
            }, token).ConfigureAwait(false);
            var source = new ProcessSource(tenant, "work", item);
            var checkpoints = new ProcessCheckpointStore(store, Microsoft.Extensions.Options.Options.Create(new EventStoreProcessOptions()), TimeProvider.System);
            bool processCandidate = await checkpoints.ContainsCandidateAsync(source, token).ConfigureAwait(false);
            processCandidate.ShouldBeTrue();
            (await checkpoints.GetAsync(source, token).ConfigureAwait(false)).Checkpoint.ShouldBe(0);
            DateTimeOffset dateDue = DateTimeOffset.UtcNow.AddHours(2);
            await WorksAppHostSmokeHarness.ParkSuspendedOnDateAsync(client, tenant, dateItem, dateDue, token).ConfigureAwait(false);
            (await CountAsync(client, tenant, dateItem, nameof(WorkItemSuspended), token).ConfigureAwait(false)).ShouldBe(1);
            string dateKey = "eventstore:reminders:v1:WorksSdkReminderActor:item:" + ReminderIdentityCodec.ComputeActorId(tenant, dateItem);
            JsonObject? dateWitness = null;
            await WaitAsync(async () =>
            {
                dateWitness = (await store.GetAsync<JsonObject>("statestore", dateKey, token).ConfigureAwait(false)).Value;
                return dateWitness?["entries"]?.AsArray().Count == 1;
            }, token).ConfigureAwait(false);
            dateWitness.ShouldNotBeNull()["tenant"]!.GetValue<string>().ShouldBe(tenant);
            dateWitness["domain"]!.GetValue<string>().ShouldBe("work");
            dateWitness["aggregate"]!.GetValue<string>().ShouldBe(dateItem);
            JsonNode dateEntry = dateWitness["entries"]![0].ShouldNotBeNull();
            dateEntry["kind"]!.GetValue<string>().ShouldBe(EffectKindCatalog.DateResume);
            dateEntry["dueUtc"]!.GetValue<DateTimeOffset>().ShouldBe(dateDue);
            dateEntry["sourceDomain"]!.GetValue<string>().ShouldBe("work");
            dateEntry["sourceAggregate"]!.GetValue<string>().ShouldBe(dateItem);
            dateEntry["reminderName"]!.GetValue<string>().ShouldStartWith("date-");
            (await CountAsync(client, tenant, dateItem, nameof(WorkItemResumed), token).ConfigureAwait(false)).ShouldBe(0);
            var dateSource = new ProcessSource(tenant, "work", dateItem);
            (await checkpoints.ContainsCandidateAsync(dateSource, token).ConfigureAwait(false)).ShouldBeTrue();
            (await checkpoints.GetAsync(dateSource, token).ConfigureAwait(false)).Checkpoint.ShouldBe(0);
            await EvidenceAsync("successful-callback-no-periodic-recovery", new { source, witness, processCandidate, dateSource, dateDue, dateWitness }, token).ConfigureAwait(false);
            if (WorksAppHostSelection.IsPlatform)
            {
                _ = await WaitForAlertRaisedAfterAsync(telemetry, degradedObservedAt, token).ConfigureAwait(false);
                telemetry.Failures.ShouldBeEmpty();
                await EvidenceAsync("disabled-recovery-otlp-alert-export", new { degradedObservedAt, points = telemetry.Points }, token).ConfigureAwait(false);
#if WORKS_PLATFORM_PARITY
                // Persist the already published source through the SDK before testing protected HTTP disposition.
                ProcessSourceState owner = (await checkpoints.AcquireAsync(source, token).ConfigureAwait(false)).ShouldNotBeNull();
                await checkpoints.ReleaseAsync(owner, token).ConfigureAwait(false);
                await EvidenceAsync("callback-protected-scoped-disposition-audit-before-mutation",
                    await WorksPlatformOperationsChecks.VerifyAsync(app, store, source, token).ConfigureAwait(false), token).ConfigureAwait(false);
#endif
                await EvidenceAsync("platform-sdk-named-mode-legacy-route-refused",
                    await WorksPlatformProjectionChecks.VerifyLegacyRouteAbsentAsync(app, client, store, tenant, item, isolation.ComponentPath, token).ConfigureAwait(false), token).ConfigureAwait(false);
                await EvidenceAsync("platform-named-conflict-durable-quarantine-with-unchanged-family",
                    await WorksPlatformProjectionChecks.VerifyQuarantineAsync(app, client, store, tenant, item, identity, token).ConfigureAwait(false), token).ConfigureAwait(false);
            }
        }, builder =>
        {
            Configure(builder, key, digestKey, isolation.ComponentPath, isolation.RedisEndpoint, [new ProcessSource(tenant, "work", item), new ProcessSource(tenant, "work", dateItem)],
                WorksAppHostSelection.IsPlatform ? telemetry.Endpoint : null, identity);
            builder.CreateResourceBuilder(builder.Resources.OfType<ProjectResource>().Single(resource => resource.Name == "works"))
                .WithEnvironment("WORKS_SDK_PROOF_CALLBACKS", "1")
                .WithEnvironment("EventStore__Reminders__ReconciliationEnabled", "false")
                .WithEnvironment("EventStore__Processes__ReconciliationEnabled", "false");
        }, "WorksSdkReminderActor", expectWorksReadinessDegraded: WorksAppHostSelection.IsPlatform,
            schedulerVolumeName: isolation.SchedulerVolumeName, certificateDirectory: isolation.CertificateDirectory,
            developmentCatalogProfilePath: WorksAppHostSelection.IsPlatform ? isolation.DevelopmentCatalogProfilePath : null).ConfigureAwait(true);
    }

    /// <summary>Both parents commit before either reservation can run. Restart while both sources are held.</summary>
    [Fact(Explicit = true)]
    public async Task TwoParentsRaceThroughRegistryAndPersistOneChildAndAttachedEdge()
    {
        WorksAppHostSmokeHarness.RequireRegistryCallerAuthority();
        CancellationToken ct = TestContext.Current.CancellationToken;
        WorksAppHostSelection.IsPlatform.ShouldBeTrue("This proof requires the qualified Platform host.");
        (await WorksAppHostSmokeHarness.PrerequisiteGapAsync(ct).ConfigureAwait(true)).ShouldBeNull();
        string suffix = Guid.NewGuid().ToString("N")[..10];
        string tenant = Environment.GetEnvironmentVariable("WORKS_REGISTRY_TENANT")
            ?? throw new InvalidOperationException("Platform must select the synthetic Registry tenant.");
        var scope = new TenantId(tenant);
        var child = new WorkItemId("work-sdk415-child-" + suffix);
        var registry = new AggregateIdentity(tenant, "work-tree", "registry");
        var binding = new ExecutorBinding(new PartyId(WorksPlatformIdentityFixture.SyntheticExecutorParty), Channel.Cli, AuthorityLevel.Contribute);
        RequestChild Request(string side) => new("request-" + side + "-" + suffix,
            new ChildRequest(scope, new WorkItemId("work-sdk415-" + side + "-" + suffix), child,
                new Obligation("  Synthetic child  ", new ExpectationReference("expectation-" + suffix)),
                Schedule: new WorkItemSchedule(Priority.High, new DateOnly(2031, 7, 15)), ExecutorBinding: binding,
                ConversationCorrelationId: new ConversationCorrelationId("conversation-" + suffix), SuspendParentUntilChildCompletes: true));
        RequestChild[] requests = [Request("left"), Request("right")];
        ProcessSource[] parents = [.. requests.Select(r => new ProcessSource(tenant, "work", r.Request.Parent.Value))];
        ProcessSource[] sources = [.. parents, new(tenant, "work", child.Value), new(tenant, "work-tree", "registry")];
        SubmitCommandRequest Submission(RequestChild request)
        {
            string id = Guid.NewGuid().ToString();
            return new(id, tenant, registry.Domain, registry.AggregateId, nameof(RequestChild),
                JsonSerializer.SerializeToElement(request), id, IdempotencyKey: id);
        }

        SubmitCommandRequest[] submissions = [.. requests.Select(Submission)];
        var isolation = await WorksSdkProofRedis.StartAsync(ct, activateSdkWriter: true).ConfigureAwait(true);
        await using var cleanup = isolation.ConfigureAwait(false);
        // Only catalog custody is run-local. Platform owns signing, identities, channels and callbacks.
        await isolation.CaptureDevelopmentCatalogProfileAsync(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), ct, enableQuiescence: true)
            .ConfigureAwait(true);

        async Task SubmitAsync(HttpClient client, SubmitCommandRequest request, CancellationToken token)
        {
            string id = await WorksAppHostSmokeHarness.SubmitCommandAsync(client, request, token).ConfigureAwait(false);
            (await WorksAppHostSmokeHarness.PollToTerminalAsync(client, registry, id, token).ConfigureAwait(false))
                .ShouldBe("Completed");
        }

        Task StartAsync(Func<DistributedApplication, HttpClient, HttpClient, CancellationToken, Task> body,
            Func<DistributedApplication, HttpClient, CancellationToken, Task>? beforeWorksHealthy = null)
            => WorksAppHostSmokeHarness.WithAppHostCoreAsync(ct, body,
                schedulerVolumeName: isolation.SchedulerVolumeName, certificateDirectory: isolation.CertificateDirectory,
                developmentCatalogProfilePath: isolation.DevelopmentCatalogProfilePath, registryTenant: tenant,
                beforeWorksHealthy: beforeWorksHealthy);

        static ProcessCheckpointStore Checkpoints(DaprClient dapr) => new(new OpenCircuitRetryStore(new DaprReadModelStore(dapr)),
            Microsoft.Extensions.Options.Options.Create(new EventStoreProcessOptions { LeaseDuration = TimeSpan.FromMinutes(10) }),
            TimeProvider.System);

        // These are ordinary SDK leases. They block the parent process workers, never the actor turns.
        var held = new List<ProcessSourceState>();
        var admissionHeads = new Dictionary<string, long>();
        await StartAsync(async (app, client, _, token) =>
        {
            using DaprClient dapr = await DaprAsync(app, token).ConfigureAwait(false);
            var checkpoints = Checkpoints(dapr);
            using DaprClient gateway = await DaprAsync(app, token, "eventstore").ConfigureAwait(false);
            await gateway.SaveStateAsync("statestore", "projection-delivery-writer-protocol",
                new { schemaVersion = 1, writerProtocolVersion = 2, cutoverCommit = "story61-isolated-fixture", activatedAt = DateTimeOffset.UtcNow },
                cancellationToken: token).ConfigureAwait(false);
            foreach (ProcessSource source in parents)
            {
                held.Add((await checkpoints.AcquireAsync(source, token).ConfigureAwait(false)).ShouldNotBeNull());
                var parent = new WorkItemId(source.Aggregate);
                await WorksAppHostSmokeHarness.SubmitToTerminalAsync(client, tenant, source.Aggregate, nameof(CreateWorkItem),
                    new CreateWorkItem(scope, parent, "Synthetic parent", new WorkItemEffort(3, new Unit("point"))), token).ConfigureAwait(false);
                await WorksAppHostSmokeHarness.SubmitToTerminalAsync(client, tenant, source.Aggregate, nameof(AssignWorkItem),
                    new AssignWorkItem(scope, parent, binding), token).ConfigureAwait(false);
                await WorksAppHostSmokeHarness.SubmitToTerminalAsync(client, tenant, source.Aggregate, nameof(ClaimWorkItem),
                    new ClaimWorkItem(scope, parent, binding), token).ConfigureAwait(false);
            }

            await Task.WhenAll(submissions.Select(command => SubmitAsync(client, command, token))).ConfigureAwait(false);
            foreach (RequestChild input in requests)
            {
                var parent = new AggregateIdentity(tenant, "work", input.Request.Parent.Value);
                await WaitAsync(async () =>
                {
                    var (_, events) = await WorksAppHostSmokeHarness.ReadStreamAsync(client, parent, token).ConfigureAwait(false);
                    if (!events.Any(e => e.EventTypeName.Split('.').Last() == nameof(ChildAdmitted))) return false;
                    var admission = WorkTreeRaceEvidence.ReadAdmission(events, input);
                    admission.ResolvedUnit.ShouldBe(new Unit("point"));
                    admissionHeads.Add(parent.AggregateId, events[^1].SequenceNumber);
                    return true;
                }, token).ConfigureAwait(false);
            }
            var (head, intake) = await WorksAppHostSmokeHarness.ReadStreamAsync(client, registry, token).ConfigureAwait(false);
            head.ShouldBe(2);
            intake.All(e => e.EventTypeName.Split('.').Last() == nameof(ChildRequested)).ShouldBeTrue();
            for (int i = 0; i < held.Count; i++)
                held[i] = await checkpoints.RenewAsync(held[i], token).ConfigureAwait(false);
            await EvidenceAsync("registry-before-restart", new { tenant, registryHead = head,
                child = child.Value, parentAdmissionHeads = admissionHeads }, token).ConfigureAwait(false);
        }).ConfigureAwait(true);

        await StartAsync(async (app, client, _, token) =>
        {
            using DaprClient dapr = await DaprAsync(app, token).ConfigureAwait(false);
            var checkpoints = Checkpoints(dapr);

            async Task<WorkTreeRaceEvidence> ObserveAsync(string phase)
            {
                await WaitAsync(async () =>
                {
                    long parentHeads = 0;
                    foreach (ProcessSource source in sources)
                    {
                        var state = await checkpoints.GetAsync(source, token).ConfigureAwait(false);
                        if (state.Status is ProcessSourceStatus.Quarantined or ProcessSourceStatus.Parked)
                            throw new InvalidOperationException("The Registry proof has an unresolved process source.");
                        if (state.Status != ProcessSourceStatus.Active || state.PendingPlan is not null || state.FailureSequence is not null)
                            return false;
                        if (source.Domain == "work-tree") { if (state.Checkpoint < 6) return false; }
                        else if (source.Aggregate == child.Value) { if (state.Checkpoint < 1) return false; }
                        else parentHeads += state.Checkpoint;
                    }
                    // One ChildSpawned and one suspension beyond the two committed admissions.
                    return parentHeads >= admissionHeads.Values.Sum() + 2;
                }, token, TimeSpan.FromSeconds(1)).ConfigureAwait(false);
                var proof = await WorkTreeRaceEvidence.ReadAsync(client, requests[0], requests[1], token).ConfigureAwait(false);
                await proof.VerifyDrainAsync(checkpoints, token).ConfigureAwait(false);
                await EvidenceAsync(phase, proof, token).ConfigureAwait(false);
                return proof;
            }

            var baseline = await ObserveAsync("registry-race-after-restart").ConfigureAwait(false);
            foreach (var command in submissions) await SubmitAsync(client, command, token).ConfigureAwait(false);
            foreach (var request in requests) await SubmitAsync(client, Submission(request), token).ConfigureAwait(false);
            (await ObserveAsync("registry-exact-retries").ConfigureAwait(false)).ShouldBe(baseline);
            RequestChild winner = requests.Single(r => r.Request.Parent.Value == baseline.Winner);
            await SubmitAsync(client, Submission(winner with { RequestId = "fresh-" + suffix }), token).ConfigureAwait(false);
            (await ObserveAsync("registry-fresh-pair").ConfigureAwait(false)).ShouldBe(baseline);
            // Copy the exact consumed authorization out of the committed child stream. This ordinary
            // submission has no trusted origin and cannot use the successful SDK receipt for the effect.
            var childAddress = new AggregateIdentity(tenant, "work", child.Value);
            var (_, childHistory) = await WorksAppHostSmokeHarness.ReadStreamAsync(client, childAddress, token).ConfigureAwait(false);
            var childEnvelope = childHistory.ShouldHaveSingleItem();
            var committedChild = Recovery.WorksRecoveryEventDecoder.Decode(childEnvelope.EventTypeName, childEnvelope.Payload)
                .ShouldBeOfType<WorkItemCreated>();
            var consumed = committedChild.Authorization.ShouldNotBeNull();
            consumed.ReservationId.ShouldBe(baseline.ReservationId);
            consumed.FencingToken.ShouldBe(baseline.FencingToken);
            var stale = new CreateWorkItem(scope, child, committedChild.Obligation.Description, committedChild.InitialEffort,
                committedChild.Schedule, committedChild.Parent, committedChild.ExecutorBinding, committedChild.ConversationCorrelationId)
                { Authorization = consumed };
            consumed.Matches(stale).ShouldBeTrue();
            await WorksAppHostSmokeHarness.RequireDeniedAsync(client, childAddress, stale, token).ConfigureAwait(false);
            (await ObserveAsync("registry-consumed-authorization-denied").ConfigureAwait(false)).ShouldBe(baseline);
            var loser = new WorkItemId(baseline.Loser);
            await WorksAppHostSmokeHarness.RequireDeniedAsync(client, new AggregateIdentity(tenant, "work", child.Value),
                new CreateWorkItem(scope, child, "Synthetic child", Parent: new(scope, loser)), token).ConfigureAwait(false);
            await WorksAppHostSmokeHarness.RequireDeniedAsync(client, new AggregateIdentity(tenant, "work", loser.Value),
                new SpawnChild(scope, loser, child, "Synthetic child", SuspendParentUntilChildCompletes: true), token).ConfigureAwait(false);
            var unused = new WorkItemId("work-sdk415-unused-" + suffix);
            var unusedAddress = new AggregateIdentity(tenant, "work", unused.Value);
            await WorksAppHostSmokeHarness.RequireMissingStreamAsync(client, unusedAddress, token).ConfigureAwait(false);
            await WorksAppHostSmokeHarness.RequireDeniedAsync(client, unusedAddress,
                new CreateWorkItem(scope, unused, "Synthetic child", Parent: new(scope, loser)), token).ConfigureAwait(false);
            await WorksAppHostSmokeHarness.RequireMissingStreamAsync(client, unusedAddress, token).ConfigureAwait(false);
            (await ObserveAsync("registry-ordinary-denials").ConfigureAwait(false)).ShouldBe(baseline);

            // Preserve all six original observations before intentionally extending the settled histories.
            var changed = winner with { Request = winner.Request with { SuspendParentUntilChildCompletes = false } };
            var winnerAddress = new AggregateIdentity(tenant, "work", baseline.Winner);
            var before = (await WorksAppHostSmokeHarness.ReadStreamAsync(client, winnerAddress, token).ConfigureAwait(false)).Events;
            var treeBefore = (await WorksAppHostSmokeHarness.ReadStreamAsync(client, registry, token).ConfigureAwait(false)).Events;
            var extended = baseline with { RegistryHead = baseline.RegistryHead + 1, WinnerHead = baseline.WinnerHead + 1 };
            for (int attempt = 0; attempt < 2; attempt++)
            {
                await SubmitAsync(client, Submission(changed), token).ConfigureAwait(false);
                await WaitAsync(async () =>
                    (await checkpoints.GetAsync(sources[^1], token).ConfigureAwait(false)).Checkpoint >= extended.RegistryHead
                    && (await checkpoints.GetAsync(parents.Single(p => p.Aggregate == baseline.Winner), token)
                        .ConfigureAwait(false)).Checkpoint >= extended.WinnerHead, token).ConfigureAwait(false);
                await extended.VerifyDrainAsync(checkpoints, token).ConfigureAwait(false);
                var after = (await WorksAppHostSmokeHarness.ReadStreamAsync(client, winnerAddress, token).ConfigureAwait(false)).Events;
                var tree = (await WorksAppHostSmokeHarness.ReadStreamAsync(client, registry, token).ConfigureAwait(false)).Events;
                WorkTreeRaceEvidence.VerifyConflict(before, after, treeBefore, tree, winner, changed);
                (await WorksAppHostSmokeHarness.ReadStreamAsync(client, childAddress, token).ConfigureAwait(false))
                    .Events.Single().Payload.ShouldBe(childEnvelope.Payload);
                (await WorksAppHostSmokeHarness.ReadStreamAsync(client, new AggregateIdentity(tenant, "work", baseline.Loser),
                    token).ConfigureAwait(false)).Head.ShouldBe(baseline.LoserHead);
            }
            await EvidenceAsync("child-conflict-replayed", new { tenant, extended.RegistryHead, extended.WinnerHead,
                extended.LoserHead, extended.ChildHead, extended.FencingToken }, token).ConfigureAwait(false);
        }, beforeWorksHealthy: async (app, client, token) =>
        {
            // While the parent leases remain held across restart, process recovery intentionally stays degraded.
            // Verify both leases survived and the Registry head is still 2, then release both parents to race
            // before awaiting healthy Works readiness.
            using DaprClient dapr = await DaprAsync(app, token, allowDegraded: true).ConfigureAwait(false);
            var checkpoints = Checkpoints(dapr);
            foreach (ProcessSourceState lease in held)
                await checkpoints.RenewAsync(lease, token).ConfigureAwait(false);
            (await WorksAppHostSmokeHarness.ReadStreamAsync(client, registry, token).ConfigureAwait(false)).Head.ShouldBe(2);
            await Task.WhenAll(held.Select(lease => checkpoints.ReleaseAsync(lease, token))).ConfigureAwait(false);
        }).ConfigureAwait(true);
    }

    /// <summary>Lost wakeups and scheduler firing recover; target-commit response loss replays its receipt across restart.</summary>
    [Fact(Explicit = true)]
    public async Task SdkRemindersAndCascadeConvergeThroughPersistedReceiptsAcrossRestart()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        if (await WorksAppHostSmokeHarness.PrerequisiteGapAsync(ct).ConfigureAwait(true) is { } gap)
        {
            Assert.Skip("SDK Redis/Dapr lane cannot run: " + gap);
            return;
        }
        WorksSdkProofRedis isolation = await WorksSdkProofRedis.StartAsync(ct, activateSdkWriter: WorksAppHostSelection.IsPlatform).ConfigureAwait(true);
        await using System.Runtime.CompilerServices.ConfiguredAsyncDisposable cleanup = isolation.ConfigureAwait(false);
        string suffix = Guid.NewGuid().ToString("N")[..10];
        string tenant = "sdk415-" + suffix;
        string dateItem = "work-sdk415-date-" + suffix;
        string expiryItem = "work-sdk415-expiry-" + suffix;
        string parentId = "work-sdk415-parent-" + suffix;
        string childId = "work-sdk415-child-" + suffix;
        using RSA rsa = RSA.Create(2048);
        string key = Convert.ToBase64String(rsa.ExportPkcs8PrivateKey());
        string digestKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        WorksPlatformTelemetryCollector telemetry = WorksAppHostSelection.IsPlatform
            ? await WorksPlatformTelemetryCollector.StartAsync(ct).ConfigureAwait(true) : new WorksPlatformTelemetryCollector();
        await using var telemetryCleanup = telemetry.ConfigureAwait(false);
        if (WorksAppHostSelection.IsPlatform)
        {
            await isolation.CaptureAuthorityAsync(key, digestKey, ct).ConfigureAwait(true);
            await isolation.CaptureDevelopmentCatalogProfileAsync(digestKey, ct, enableQuiescence: true).ConfigureAwait(true);
        }
        string? committedEffect = null;
        string? resumedEffect = null;
        string resumeParent = "work-sdk415-await-parent-" + suffix;
        string resumeChild = "work-sdk415-completed-child-" + suffix;
        var resumeChildSource = new ProcessSource(tenant, "work", resumeChild);
        string rescheduled = "work-sdk415-rescheduled-" + suffix;
        // The Executor view reads only its own Assigned and the Queued items. Every other source here ends terminal or
        // InProgress, so this twelfth source stays Assigned to the synthetic Executor for the delegated restart and
        // rollback queries. It adds no effect, reminder or await.
        string executorItem = "work-sdk416-executor-" + suffix;
        ProcessSource[] recoveryGrants = [.. new[] { rescheduled, expiryItem, dateItem, parentId, childId,
            childId + "-1", childId + "-2", childId + "-3", childId + "-4", resumeParent, resumeChild, executorItem }
            .Select(id => new ProcessSource(tenant, "work", id))];
        WorksPlatformIdentityFixture identity = await WorksPlatformIdentityFixture.StartAsync(tenant,
            WorksPlatformIdentityFixture.SyntheticExecutorParty, WorksPlatformIdentityFixture.SyntheticExecutorActor, ct).ConfigureAwait(true);
        await using var identityCleanup = identity.ConfigureAwait(false);
        Action<IDistributedApplicationTestingBuilder> configure = builder =>
        {
            Configure(builder, key, digestKey, isolation.ComponentPath, isolation.RedisEndpoint,
                recoveryGrants, WorksAppHostSelection.IsPlatform ? telemetry.Endpoint : null, identity, allowLegacyTreeSetup: true);
            if (WorksAppHostSelection.IsPlatform)
            {
                builder.CreateResourceBuilder(builder.Resources.OfType<ProjectResource>().Single(resource => resource.Name == "works"))
                    .WithEnvironment("WORKS_SDK_PROOF_CALLBACKS", tenant + ":" + executorItem);
            }
        };
        WorksSubscriberRollbackProof? subscriberProof = null;
        string? expiryCascadeEffect = null;
        WorkItemExpirySchedule? childScheduledExpiry = null;

        // Reuse the existing two expiry sources, preserving the twelve-source bounded fixture profile.
        await WorksAppHostSmokeHarness.WithAppHostAsync(ct, async (app, client, _sidecar, token) =>
        {
            using var retryingClient = new HttpClient(new WorksSdkProofOrdinaryRetryHandler(client, token => WorksSdkProofDiagnostics.CaptureAsync(app, token)))
                { BaseAddress = client.BaseAddress, Timeout = TimeSpan.FromMinutes(2) };
            client = retryingClient;
            using DaprClient dapr = await DaprAsync(app, token).ConfigureAwait(false);
            var store = new OpenCircuitRetryStore(new DaprReadModelStore(dapr));
            using DaprClient gatewayDapr = await DaprAsync(app, token, "eventstore").ConfigureAwait(false);
            await gatewayDapr.SaveStateAsync("statestore", "projection-delivery-writer-protocol",
                new { schemaVersion = 1, writerProtocolVersion = 2, cutoverCommit = "story415-isolated-fixture", activatedAt = DateTimeOffset.UtcNow },
                cancellationToken: token).ConfigureAwait(false);
            var tenantId = new TenantId(tenant);
            var executorBinding = new ExecutorBinding(new PartyId(identity.Party), Channel.Cli, AuthorityLevel.Contribute);
            string executorObligation = WorksAppHostSelection.IsPlatform
                ? WorksSubscriberRollbackProof.NearWriterLimitObligation()
                : "Executor-visible delegated query item";
            await WorksAppHostSmokeHarness.SubmitToTerminalAsync(client, tenant, executorItem, nameof(CreateWorkItem),
                new CreateWorkItem(tenantId, new WorkItemId(executorItem), executorObligation), token).ConfigureAwait(false);
            if (WorksAppHostSelection.IsPlatform)
            {
                subscriberProof = await WorksSubscriberRollbackProof.ObserveAsync(
                    dapr, isolation.RedisEndpoint, tenant, executorItem, executorObligation, token).ConfigureAwait(false);
                await EvidenceAsync("near-writer-limit-subscriber-delivered", subscriberProof, token).ConfigureAwait(false);
            }
            await WorksAppHostSmokeHarness.SubmitToTerminalAsync(client, tenant, executorItem, nameof(AssignWorkItem),
                new AssignWorkItem(tenantId, new WorkItemId(executorItem), executorBinding), token).ConfigureAwait(false);
            var expiryParent = new WorkItemId(rescheduled);
            var expiryChild = new WorkItemId(expiryItem);
            DateTimeOffset oldDue = DateTimeOffset.UtcNow.AddSeconds(12);
            DateTimeOffset currentDue = oldDue.AddSeconds(30);
            WorkItemExpirySchedule Schedule(DateTimeOffset instant, long revision) => new(instant,
                ReminderIdentityCodec.ComputeScheduleToken(tenant, rescheduled, instant, revision), revision);
            await WorksAppHostSmokeHarness.SubmitToTerminalAsync(client, tenant, rescheduled, nameof(CreateWorkItem),
                new CreateWorkItem(tenantId, expiryParent, "Rescheduled expiry parent", Expiry: Schedule(oldDue, 1)), token).ConfigureAwait(false);
            await WorksAppHostSmokeHarness.SubmitToTerminalAsync(client, tenant, rescheduled, nameof(RescheduleWorkItem),
                new RescheduleWorkItem(tenantId, expiryParent, new WorkItemSchedule(), Expiry: Schedule(currentDue, 2)), token).ConfigureAwait(false);
            await WorksLegacyTreeProofRequests.SubmitSpawnChildToTerminalAsync(app, client, tenant, rescheduled,
                new SpawnChild(tenantId, expiryParent, expiryChild, "Cascade expiry child"), token).ConfigureAwait(false);
            DateTimeOffset childDue = currentDue.AddHours(1);
            childScheduledExpiry = new WorkItemExpirySchedule(childDue,
                ReminderIdentityCodec.ComputeScheduleToken(tenant, expiryItem, childDue, 1), 1);
            await WorksAppHostSmokeHarness.SubmitToTerminalAsync(client, tenant, expiryItem, nameof(CreateWorkItem),
                new CreateWorkItem(tenantId, expiryChild, "Witnessed child", Parent: new ParentWorkItemReference(tenantId, expiryParent), Expiry: childScheduledExpiry), token).ConfigureAwait(false);
            _ = await ReadModelWritePolicy.UpdateAsync<WorksSdkProofFaultState>(store, "statestore", "story415:fail-after-commit:" + tenant,
                _ => new WorksSdkProofFaultState(true) { EffectKind = EffectKindCatalog.CascadeExpire }, maxAttempts: 8, cancellationToken: token).ConfigureAwait(false);
            TimeSpan staleDelay = oldDue.AddSeconds(1) - DateTimeOffset.UtcNow;
            if (staleDelay > TimeSpan.Zero) await Task.Delay(staleDelay, token).ConfigureAwait(false);
            (await CountAsync(client, tenant, rescheduled, nameof(WorkItemExpired), token).ConfigureAwait(false)).ShouldBe(0);
            (await CountAsync(client, tenant, expiryItem, nameof(WorkItemExpired), token).ConfigureAwait(false)).ShouldBe(0);
            await WaitAsync(async () =>
            {
                expiryCascadeEffect = (await store.GetAsync<WorksSdkProofFaultState>("statestore", "story415:fail-after-commit:" + tenant, token)
                    .ConfigureAwait(false)).Value?.CommittedEffectId;
                return expiryCascadeEffect is not null;
            }, token).ConfigureAwait(false);
            expiryCascadeEffect.ShouldBe(EffectIdentityCodec.ComputeEffectId(new EffectIdentity(tenant, "work", rescheduled, 4,
                EffectKindCatalog.CascadeExpire, "work", expiryItem, 0)));
            int childExpired = await CountAsync(client, tenant, expiryItem, nameof(WorkItemExpired), token).ConfigureAwait(false);
            childExpired.ShouldBe(1);
            var childStream = new AggregateIdentity(tenant, "work", expiryItem);
            await WaitAsync(async () =>
            {
                try
                {
                    var (_, facts) = await WorksAppHostSmokeHarness.ReadStreamAsync(client, childStream, token).ConfigureAwait(false);
                    var created = JsonSerializer.Deserialize<WorkItemCreated>(facts.Single(fact =>
                        fact.EventTypeName.EndsWith(nameof(WorkItemCreated), StringComparison.Ordinal)).Payload, JsonSerializerOptions.Web)!;
                    created.Expiry.ShouldBe(childScheduledExpiry);
                    var expired = JsonSerializer.Deserialize<WorkItemExpired>(facts.Single(fact =>
                        fact.EventTypeName.EndsWith(nameof(WorkItemExpired), StringComparison.Ordinal)).Payload, JsonSerializerOptions.Web)!;
                    expired.ExpiryWitness.ShouldBeNull();
                    return true;
                }
                catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.ServiceUnavailable)
                {
                    return false;
                }
            }, token).ConfigureAwait(false);
            var parentStream = new AggregateIdentity(tenant, "work", rescheduled);
            await WaitAsync(async () =>
            {
                try
                {
                    var (_, facts) = await WorksAppHostSmokeHarness.ReadStreamAsync(client, parentStream, token).ConfigureAwait(false);
                    var expired = JsonSerializer.Deserialize<WorkItemExpired>(facts.Single(fact =>
                        fact.EventTypeName.EndsWith(nameof(WorkItemExpired), StringComparison.Ordinal)).Payload, JsonSerializerOptions.Web)!;
                    expired.ExpiryWitness.ShouldBe(Schedule(currentDue, 2));
                    await EvidenceAsync("rescheduled-expiry-committed-current-witness", expired, token).ConfigureAwait(false);
                    return true;
                }
                catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.ServiceUnavailable)
                {
                    return false;
                }
            }, token).ConfigureAwait(false);
            var checkpoint = (await store.GetAsync<ProcessSourceState>("statestore", ProcessStateKeys.Source(new ProcessSource(tenant, "work", rescheduled)), token).ConfigureAwait(false)).Value!;
            checkpoint.Checkpoint.ShouldBe(3);
            var effect = checkpoint.PendingPlan!.Effects.ShouldHaveSingleItem();
            effect.Kind.ShouldBe(EffectKindCatalog.CascadeExpire);
            JsonSerializer.Deserialize<ExpireWorkItem>(effect.CommandPayload)!.ExpiryWitness.ShouldBeNull();
            await EvidenceAsync("cascade-expiry-target-commit-before-checkpoint", new { expiryCascadeEffect, childScheduledExpiry, checkpoint, childExpired }, token).ConfigureAwait(false);
            await WaitForNamedProjectionLifecycleIdleAsync(app, tenant, recoveryGrants, token).ConfigureAwait(false);
        }, configure, "WorksSdkReminderActor", schedulerVolumeName: isolation.SchedulerVolumeName, certificateDirectory: isolation.CertificateDirectory,
            developmentCatalogProfilePath: WorksAppHostSelection.IsPlatform ? isolation.DevelopmentCatalogProfilePath : null).ConfigureAwait(true);

        await WorksAppHostSmokeHarness.WithAppHostAsync(ct, async (app, client, sidecar, token) =>
        {
            using var retryingClient = new HttpClient(new WorksSdkProofOrdinaryRetryHandler(client, token => WorksSdkProofDiagnostics.CaptureAsync(app, token)))
                { BaseAddress = client.BaseAddress, Timeout = TimeSpan.FromMinutes(2) };
            client = retryingClient;
            using DaprClient dapr = await DaprAsync(app, token).ConfigureAwait(false);
            var store = new OpenCircuitRetryStore(new DaprReadModelStore(dapr));
            await WaitAsync(async () => (await store.GetAsync<ProcessSourceState>("statestore",
                ProcessStateKeys.Source(new ProcessSource(tenant, "work", rescheduled)), token).ConfigureAwait(false)).Value?.Checkpoint == 4,
                token).ConfigureAwait(false);
            WorksSdkProofFaultState replay = (await store.GetAsync<WorksSdkProofFaultState>("statestore", "story415:fail-after-commit:" + tenant, token).ConfigureAwait(false)).Value!;
            replay.ReplayObserved.ShouldBeTrue();
            int childExpired = await CountAsync(client, tenant, expiryItem, nameof(WorkItemExpired), token).ConfigureAwait(false);
            childExpired.ShouldBe(1);
            ResourceEvent gateway = await WorksAppHostTestReadiness.WaitForResourceHealthyAsync(app, "eventstore", token, token).ConfigureAwait(false);
            using HttpClient actorState = await WorksAppHostTestReadiness.CreateDaprClientAsync(app, gateway, "EventStore", token).ConfigureAwait(false);
            string expiryActor = new AggregateIdentity(tenant, "work", expiryItem).ActorId;
            using HttpResponseMessage persisted = await actorState.GetAsync($"v1.0/actors/AggregateActor/{Uri.EscapeDataString(expiryActor)}/state/effect_receipt_{expiryCascadeEffect}", token).ConfigureAwait(false);
            persisted.EnsureSuccessStatusCode();
            JsonElement expiryReceipt = await persisted.Content.ReadFromJsonAsync<JsonElement>(token).ConfigureAwait(false);
            expiryReceipt.GetProperty("purpose").GetString().ShouldBe("works.cascade-expire");
            expiryReceipt.GetProperty("disposition").GetInt32().ShouldBe((int)TrustedEffectDisposition.Success);
            var expiryCheckpoint = (await store.GetAsync<ProcessSourceState>("statestore", ProcessStateKeys.Source(new ProcessSource(tenant, "work", rescheduled)), token).ConfigureAwait(false)).Value!;
            expiryCheckpoint.PendingPlan.ShouldBeNull();
            await EvidenceAsync("cascade-expiry-restart-receipt-and-checkpoint", new { expiryCascadeEffect, childScheduledExpiry, expiryReceipt, replay, expiryCheckpoint, childExpired }, token).ConfigureAwait(false);
            var tenantId = new TenantId(tenant);

            // Leave time for four committed commands and periodic discovery before the witness can fire.
            DateTimeOffset dateDue = DateTimeOffset.UtcNow.AddSeconds(90);
            await WorksAppHostSmokeHarness.ParkSuspendedOnDateAsync(client, tenant, dateItem, dateDue, token).ConfigureAwait(false);
            string actor = ReminderIdentityCodec.ComputeActorId(tenant, dateItem);
            string stateKey = "eventstore:reminders:v1:WorksSdkReminderActor:item:" + actor;
            JsonObject? witness = null;
            try
            {
                await WaitAsync(async () =>
                {
                    witness = (await store.GetAsync<JsonObject>("statestore", stateKey, token).ConfigureAwait(false)).Value;
                    return witness?["entries"]?.AsArray().Count > 0;
                }, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                await EvidenceAsync("date-registration-timeout", new { dateDue, witness,
                    resumed = await CountAsync(client, tenant, dateItem, nameof(WorkItemResumed), token).ConfigureAwait(false) }, token).ConfigureAwait(false);
                await WorksSdkProofDiagnostics.CaptureAsync(app, token).ConfigureAwait(false);
                throw;
            }
            dateDue.ShouldBeGreaterThan(DateTimeOffset.UtcNow, "the future reminder must be deleted before it can fire");
            string name = witness!["entries"]![0]!["reminderName"]!.GetValue<string>();
            using (HttpResponseMessage deleted = await sidecar.DeleteAsync(
                $"v1.0/actors/WorksSdkReminderActor/{actor}/reminders/{name}", token).ConfigureAwait(false))
                deleted.EnsureSuccessStatusCode();
            if (WorksAppHostSelection.IsPlatform)
            {
                await EvidenceAsync("concurrent-sdk-reminder-reissue-start", new { dateDue, actor, name }, token).ConfigureAwait(false);
                await EvidenceAsync("concurrent-sdk-reminder-reissue-after-lost-scheduler-wakeup",
                    await WorksPlatformRecoveryChecks.ReissueConcurrentlyAsync(app, sidecar, tenant, dateItem, name, token).ConfigureAwait(false), token).ConfigureAwait(false);
            }
            // The bounded state poll treats SDK not-ready/unavailable reads as unresolved until a complete stream is available.
            await WaitAsync(async () => await CountAsync(client, tenant, dateItem, nameof(WorkItemResumed), token).ConfigureAwait(false) == 1,
                token).ConfigureAwait(false);

            var parent = new WorkItemId(parentId);
            await WorksAppHostSmokeHarness.SubmitToTerminalAsync(client, tenant, parentId, nameof(CreateWorkItem),
                new CreateWorkItem(tenantId, parent, "Synthetic cascade parent"), token).ConfigureAwait(false);
            for (int ordinal = 0; ordinal < 5; ordinal++)
            {
                var target = new WorkItemId(ordinal == 0 ? childId : childId + "-" + ordinal);
                await WorksLegacyTreeProofRequests.SubmitSpawnChildToTerminalAsync(app, client, tenant, parentId,
                    new SpawnChild(tenantId, parent, target, "Synthetic five-child cascade"), token).ConfigureAwait(false);
                if (ordinal != 0)
                    await WorksAppHostSmokeHarness.SubmitToTerminalAsync(client, tenant, target.Value, nameof(CreateWorkItem),
                        new CreateWorkItem(tenantId, target, "Synthetic five-child cascade", Parent: new ParentWorkItemReference(tenantId, parent)), token).ConfigureAwait(false);
            }
            _ = await ReadModelWritePolicy.UpdateAsync<WorksSdkProofFaultState>(store, "statestore", "story415:fail-after-commit:" + tenant,
                _ => new WorksSdkProofFaultState(true), maxAttempts: 8, cancellationToken: token).ConfigureAwait(false);
            await WorksAppHostSmokeHarness.SubmitToTerminalAsync(client, tenant, parentId, nameof(CancelWorkItem),
                new CancelWorkItem(tenantId, parent), token).ConfigureAwait(false);
            ProcessSourceState? creationGap = null;
            try
            {
                await WaitAsync(async () =>
                {
                    creationGap = (await store.GetAsync<ProcessSourceState>("statestore",
                        ProcessStateKeys.Source(new ProcessSource(tenant, "work", parentId)), token).ConfigureAwait(false)).Value;
                    return creationGap?.ReasonCode == "evidence-unavailable";
                }, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException exception) when (!token.IsCancellationRequested)
            {
                await EvidenceAsync("canonical-related-child-creation-gap-timeout", creationGap!, token).ConfigureAwait(false);
                throw new TimeoutException($"Delayed-child evidence was not observed. Checkpoint={creationGap?.Checkpoint} Status={creationGap?.Status} Reason={creationGap?.ReasonCode} FailureSequence={creationGap?.FailureSequence}.", exception);
            }
            creationGap!.Checkpoint.ShouldBe(6);
            creationGap.FailureSequence.ShouldBe(7);
            creationGap.PendingPlan.ShouldBeNull();
            int existingChildCancellations = 0;
            for (int ordinal = 1; ordinal < 5; ordinal++)
                existingChildCancellations += await CountAsync(client, tenant, childId + "-" + ordinal, nameof(WorkItemCancelled), token).ConfigureAwait(false);
            existingChildCancellations.ShouldBe(0);
            var gapOptions = Microsoft.Extensions.Options.Options.Create(new EventStoreProcessOptions { SupportedCandidateCount = SupportedCandidates });
            ProcessSweepState? gapSweep = null;
            await WaitAsync(async () =>
            {
                gapSweep = await new ProcessSweepStore(store, gapOptions, TimeProvider.System).GetAsync(token).ConfigureAwait(false);
                return gapSweep.Unresolved > 0 && gapSweep.Reasons.ContainsKey("evidence-unavailable");
            }, token).ConfigureAwait(false);
            var gapHealth = await new ProcessReadinessHealthCheck(new ProcessSweepStore(store, gapOptions, TimeProvider.System), gapOptions, TimeProvider.System)
                .CheckHealthAsync(new Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext(), token).ConfigureAwait(false);
            gapHealth.Status.ShouldBe(Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Degraded);
            DateTimeOffset degradedObservedAt = DateTimeOffset.UtcNow;
            WorksPlatformMetricPoint? alertRaisedAfterDegraded = WorksAppHostSelection.IsPlatform
                ? await WaitForAlertRaisedAfterAsync(telemetry, degradedObservedAt, token).ConfigureAwait(false) : null;
            await EvidenceAsync("canonical-related-child-creation-gap", new { creationGap, gapSweep, readiness = gapHealth.Status.ToString(), existingChildCancellations,
                degradedObservedAt, alertRaisedAfterDegraded }, token).ConfigureAwait(false);
            await WorksAppHostSmokeHarness.SubmitToTerminalAsync(client, tenant, childId, nameof(CreateWorkItem),
                new CreateWorkItem(tenantId, new WorkItemId(childId), "Synthetic delayed child creation", Parent: new ParentWorkItemReference(tenantId, parent)), token).ConfigureAwait(false);
            var cascadeSource = new ProcessSource(tenant, "work", parentId);
            await EvidenceAsync("cascade-after-delayed-child-created",
                await WorksProcessFailureEvidence.CaptureAsync(store, cascadeSource, token).ConfigureAwait(false), token).ConfigureAwait(false);
            try
            {
                // The target receipt survives restart. Poll it once per second while the five child reads run.
                await WaitAsync(async () =>
                {
                    committedEffect = (await store.GetAsync<WorksSdkProofFaultState>("statestore", "story415:fail-after-commit:" + tenant, token)
                        .ConfigureAwait(false)).Value?.CommittedEffectId;
                    return committedEffect is not null;
                }, token, pollInterval: TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                await EvidenceAsync("cascade-target-commit-wait-timeout",
                    await WorksProcessFailureEvidence.CaptureAsync(store, cascadeSource, token).ConfigureAwait(false), token).ConfigureAwait(false);
                throw;
            }
            int childCancelled = await CountAsync(client, tenant, childId, nameof(WorkItemCancelled), token).ConfigureAwait(false);
            childCancelled.ShouldBe(1);
            ProcessSourceState checkpoint = (await store.GetAsync<ProcessSourceState>("statestore",
                ProcessStateKeys.Source(new ProcessSource(tenant, "work", parentId)), token).ConfigureAwait(false)).Value!;
            checkpoint.Checkpoint.ShouldBeLessThan(7);
            checkpoint.PendingPlan!.Effects.Count.ShouldBe(5);
            await EvidenceAsync("cascade-target-commit-before-checkpoint", new { committedEffect, checkpoint, childCancelled }, token).ConfigureAwait(false);
            await WaitForNamedProjectionLifecycleIdleAsync(app, tenant, recoveryGrants, token).ConfigureAwait(false);
            await EvidenceAsync("cascade-after-named-projection-idle-before-stop",
                await WorksProcessFailureEvidence.CaptureAsync(store, cascadeSource, token).ConfigureAwait(false), token).ConfigureAwait(false);
        }, configure, "WorksSdkReminderActor", schedulerVolumeName: isolation.SchedulerVolumeName, certificateDirectory: isolation.CertificateDirectory,
            developmentCatalogProfilePath: WorksAppHostSelection.IsPlatform ? isolation.DevelopmentCatalogProfilePath : null).ConfigureAwait(true);

        await WorksAppHostSmokeHarness.WithAppHostAsync(ct, async (app, client, _sidecar, token) =>
        {
            using var retryingClient = new HttpClient(new WorksSdkProofOrdinaryRetryHandler(client, token => WorksSdkProofDiagnostics.CaptureAsync(app, token)))
                { BaseAddress = client.BaseAddress, Timeout = TimeSpan.FromMinutes(2) };
            client = retryingClient;
            using DaprClient dapr = await DaprAsync(app, token).ConfigureAwait(false);
            var store = new OpenCircuitRetryStore(new DaprReadModelStore(dapr));
            await WaitAsync(async () => (await store.GetAsync<ProcessSourceState>("statestore",
                ProcessStateKeys.Source(new ProcessSource(tenant, "work", parentId)), token).ConfigureAwait(false)).Value?.Checkpoint >= 7,
                token).ConfigureAwait(false);
            for (int ordinal = 0; ordinal < 5; ordinal++)
            {
                string target = ordinal == 0 ? childId : childId + "-" + ordinal;
                (await CountAsync(client, tenant, target, nameof(WorkItemCancelled), token).ConfigureAwait(false)).ShouldBe(1);
            }
            (await CountAsync(client, tenant, expiryItem, nameof(WorkItemExpired), token).ConfigureAwait(false)).ShouldBe(1);
            (await WorksAppHostSmokeHarness.CountResumedAsync(client, tenant, dateItem, token).ConfigureAwait(false)).ShouldBe(1);
            ResourceEvent gateway = await WorksAppHostTestReadiness.WaitForResourceHealthyAsync(app, "eventstore", token, token).ConfigureAwait(false);
            using HttpClient actorState = await WorksAppHostTestReadiness.CreateDaprClientAsync(app, gateway, "EventStore", token).ConfigureAwait(false);
            string actorId = new AggregateIdentity(tenant, "work", childId).ActorId;
            using HttpResponseMessage receipt = await actorState.GetAsync(
                $"v1.0/actors/AggregateActor/{Uri.EscapeDataString(actorId)}/state/effect_receipt_{committedEffect}", token).ConfigureAwait(false);
            receipt.EnsureSuccessStatusCode();
            string receiptBody = await receipt.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            receiptBody.ShouldContain(committedEffect!);
            var cascadeReceipts = new List<object>();
            for (int ordinal = 0; ordinal < 5; ordinal++)
            {
                string target = ordinal == 0 ? childId : childId + "-" + ordinal;
                string effectId = EffectIdentityCodec.ComputeEffectId(new EffectIdentity(tenant, "work", parentId,
                    7, EffectKindCatalog.CascadeCancel, "work", target, 0));
                string targetActor = new AggregateIdentity(tenant, "work", target).ActorId;
                using HttpResponseMessage persistedReceipt = await actorState.GetAsync(
                    $"v1.0/actors/AggregateActor/{Uri.EscapeDataString(targetActor)}/state/effect_receipt_{effectId}", token).ConfigureAwait(false);
                persistedReceipt.EnsureSuccessStatusCode();
                string persistedBody = await persistedReceipt.Content.ReadAsStringAsync(token).ConfigureAwait(false);
                persistedBody.ShouldContain(effectId);
                int cancelled = await CountAsync(client, tenant, target, nameof(WorkItemCancelled), token).ConfigureAwait(false);
                cancelled.ShouldBe(1);
                cascadeReceipts.Add(new { target, effectId, receipt = JsonSerializer.Deserialize<JsonElement>(persistedBody), cancelled });
            }
            await EvidenceAsync("five-child-persisted-target-receipts", cascadeReceipts, token).ConfigureAwait(false);
            await WaitAsync(async () => await CountAsync(client, tenant, rescheduled, nameof(WorkItemExpired), token).ConfigureAwait(false) == 1, token).ConfigureAwait(false);
            await EvidenceAsync("cascade-restart-receipt-and-checkpoint", new { committedEffect, receipt = JsonSerializer.Deserialize<JsonElement>(receiptBody),
                checkpoint = (await store.GetAsync<ProcessSourceState>("statestore", ProcessStateKeys.Source(new ProcessSource(tenant, "work", parentId)), token).ConfigureAwait(false)).Value }, token).ConfigureAwait(false);

            var tenantId = new TenantId(tenant);
            var parent = new WorkItemId(resumeParent);
            var child = new WorkItemId(resumeChild);
            var binding = new ExecutorBinding(new PartyId("synthetic-worker"), Channel.Cli, AuthorityLevel.Contribute);
            await WorksAppHostSmokeHarness.SubmitToTerminalAsync(client, tenant, resumeParent, nameof(CreateWorkItem), new CreateWorkItem(tenantId, parent, "Awaiting parent"), token).ConfigureAwait(false);
            await WorksLegacyTreeProofRequests.SubmitSpawnChildToTerminalAsync(app, client, tenant, resumeParent, new SpawnChild(tenantId, parent, child, "Completing child"), token).ConfigureAwait(false);
            await WorksAppHostSmokeHarness.SubmitToTerminalAsync(client, tenant, resumeChild, nameof(CreateWorkItem), new CreateWorkItem(tenantId, child, "Completing child", Parent: new ParentWorkItemReference(tenantId, parent)), token).ConfigureAwait(false);
            foreach ((string item, WorkItemId id) in new[] { (resumeParent, parent), (resumeChild, child) })
            {
                await WorksAppHostSmokeHarness.SubmitToTerminalAsync(client, tenant, item, nameof(AssignWorkItem), new AssignWorkItem(tenantId, id, binding), token).ConfigureAwait(false);
                await WorksAppHostSmokeHarness.SubmitToTerminalAsync(client, tenant, item, nameof(ClaimWorkItem), new ClaimWorkItem(tenantId, id, binding), token).ConfigureAwait(false);
            }
            await WorksAppHostSmokeHarness.SubmitToTerminalAsync(client, tenant, resumeParent, nameof(SuspendWorkItem), new SuspendWorkItem(tenantId, parent, [AwaitCondition.ChildCompleted(child)]), token).ConfigureAwait(false);
            _ = await ReadModelWritePolicy.UpdateAsync<WorksSdkProofFaultState>(store, "statestore", "story415:fail-after-commit:" + tenant,
                _ => new WorksSdkProofFaultState(false) { HoldDelegation = true }, maxAttempts: 8, cancellationToken: token).ConfigureAwait(false);
            await WorksAppHostSmokeHarness.SubmitToTerminalAsync(client, tenant, resumeChild, nameof(CompleteWorkItem), new CompleteWorkItem(tenantId, child), token).ConfigureAwait(false);
            // The completion is discovered from projection membership on a later sweep cycle. A busy
            // proof host can spend the ordinary two-minute poll inside earlier sources, so this wait
            // allows one extra cycle and fails immediately once the completion is checkpointed without a plan.
            await WaitForRetainedPlanAsync(store, new ProcessSource(tenant, "work", resumeChild), expectedSequence: 4, token).ConfigureAwait(false);
            // Consume the await through an ordinary command after the SDK retained its exact plan.
            // The trusted effect must then commit a no-op receipt without another domain event.
            await WorksAppHostSmokeHarness.SubmitToTerminalAsync(client, tenant, resumeParent, nameof(ResumeWorkItem),
                new ResumeWorkItem(tenantId, parent, AwaitCondition.ChildCompleted(child)), token).ConfigureAwait(false);
            _ = await ReadModelWritePolicy.UpdateAsync<WorksSdkProofFaultState>(store, "statestore", "story415:fail-after-commit:" + tenant,
                _ => new WorksSdkProofFaultState(true), maxAttempts: 8, cancellationToken: token).ConfigureAwait(false);
            await WaitAsync(async () =>
            {
                resumedEffect = (await store.GetAsync<WorksSdkProofFaultState>("statestore", "story415:fail-after-commit:" + tenant, token).ConfigureAwait(false)).Value?.CommittedEffectId;
                return resumedEffect is not null;
            }, token).ConfigureAwait(false);
            int parentResumed = await WorksAppHostSmokeHarness.CountResumedAsync(client, tenant, resumeParent, token).ConfigureAwait(false);
            parentResumed.ShouldBe(1);
            ProcessSourceState beforeResumeCheckpoint = (await store.GetAsync<ProcessSourceState>("statestore", ProcessStateKeys.Source(new ProcessSource(tenant, "work", resumeChild)), token).ConfigureAwait(false)).Value!;
            beforeResumeCheckpoint.Checkpoint.ShouldBeLessThan(4);
            beforeResumeCheckpoint.PendingPlan!.Effects.Count.ShouldBe(1);
            var lostNoOp = (await store.GetAsync<WorksSdkProofFaultState>("statestore", "story415:fail-after-commit:" + tenant, token).ConfigureAwait(false)).Value!;
            lostNoOp.Disposition.ShouldBe(TrustedEffectDisposition.NoOp);
            await EvidenceAsync("child-resume-noop-receipt-before-checkpoint", new { resumedEffect, checkpoint = beforeResumeCheckpoint, lostNoOp, parentResumed }, token).ConfigureAwait(false);
            if (WorksAppHostSelection.IsPlatform)
                await EvidenceAsync("paged-process-candidates-pre-restart",
                    await WorksPlatformRecoveryChecks.RepackCandidatePagesAsync(store, tenant, recoveryGrants, token).ConfigureAwait(false), token).ConfigureAwait(false);
            await WaitForNamedProjectionLifecycleIdleAsync(app, tenant, recoveryGrants, token).ConfigureAwait(false);
        }, configure, "WorksSdkReminderActor", schedulerVolumeName: isolation.SchedulerVolumeName, certificateDirectory: isolation.CertificateDirectory,
            developmentCatalogProfilePath: WorksAppHostSelection.IsPlatform ? isolation.DevelopmentCatalogProfilePath : null).ConfigureAwait(true);

        await WorksAppHostSmokeHarness.WithAppHostAsync(ct, async (app, client, _sidecar, token) =>
        {
            using var retryingClient = new HttpClient(new WorksSdkProofOrdinaryRetryHandler(client, token => WorksSdkProofDiagnostics.CaptureAsync(app, token)))
                { BaseAddress = client.BaseAddress, Timeout = TimeSpan.FromMinutes(2) };
            client = retryingClient;
            using DaprClient dapr = await DaprAsync(app, token).ConfigureAwait(false);
            var store = new OpenCircuitRetryStore(new DaprReadModelStore(dapr));
            await WaitAsync(async () => (await store.GetAsync<ProcessSourceState>("statestore", ProcessStateKeys.Source(resumeChildSource), token).ConfigureAwait(false)).Value?.Checkpoint >= 4, token).ConfigureAwait(false);
            (await WorksAppHostSmokeHarness.CountResumedAsync(client, tenant, resumeParent, token).ConfigureAwait(false)).ShouldBe(1);
            ResourceEvent gateway = await WorksAppHostTestReadiness.WaitForResourceHealthyAsync(app, "eventstore", token, token).ConfigureAwait(false);
            using HttpClient actorState = await WorksAppHostTestReadiness.CreateDaprClientAsync(app, gateway, "EventStore", token).ConfigureAwait(false);
            using HttpResponseMessage receipt = await actorState.GetAsync($"v1.0/actors/AggregateActor/{Uri.EscapeDataString(new AggregateIdentity(tenant, "work", resumeParent).ActorId)}/state/effect_receipt_{resumedEffect}", token).ConfigureAwait(false);
            receipt.EnsureSuccessStatusCode();
            string body = await receipt.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            body.ShouldContain(resumedEffect!);
            var replay = (await store.GetAsync<WorksSdkProofFaultState>("statestore", "story415:fail-after-commit:" + tenant, token).ConfigureAwait(false)).Value!;
            replay.Disposition.ShouldBe(TrustedEffectDisposition.NoOp);
            replay.ReplayObserved.ShouldBeTrue();
            ProcessSweepState? completedSweep = null;
            await WaitAsync(async () =>
            {
                completedSweep = (await store.GetAsync<ProcessSweepState>("statestore", ProcessStateKeys.Sweep, token).ConfigureAwait(false)).Value;
                return completedSweep?.Complete == true && completedSweep.Unresolved == 0;
            }, token).ConfigureAwait(false);
            completedSweep!.RetainedCandidates.ShouldBe(recoveryGrants.Length);
            await EvidenceAsync("complete-supported-process-coverage", completedSweep, token).ConfigureAwait(false);
            await EvidenceAsync("child-resume-noop-restart-receipt-and-checkpoint", new { resumedEffect, replay, receipt = JsonSerializer.Deserialize<JsonElement>(body),
                checkpoint = (await store.GetAsync<ProcessSourceState>("statestore", ProcessStateKeys.Source(resumeChildSource), token).ConfigureAwait(false)).Value }, token).ConfigureAwait(false);
            if (WorksAppHostSelection.IsPlatform)
            {
#if WORKS_PLATFORM_PARITY
                await EvidenceAsync("paged-process-restart-and-shared-store-owner-fencing",
                    await WorksPlatformRecoveryChecks.VerifyPagesAndOwnershipAsync(store, tenant, recoveryGrants, token).ConfigureAwait(false), token).ConfigureAwait(false);
                await EvidenceAsync("protected-scoped-disposition-audit-before-mutation",
                    await WorksPlatformOperationsChecks.VerifyAsync(app, store, resumeChildSource, token).ConfigureAwait(false), token).ConfigureAwait(false);
                await EvidenceAsync("platform-named-redelivery-capture-through-commit-complete-family",
                    await WorksPlatformProjectionChecks.VerifyAsync(app, client, store, tenant, executorItem, identity, token,
                        expectedSources: recoveryGrants.Length).ConfigureAwait(false), token).ConfigureAwait(false);
#endif
                await EvidenceAsync("platform-query-and-explicit-receipt-replay",
                    await WorksPlatformRollbackChecks.VerifyAsync(app, client, rsa, tenant, resumeParent, resumedEffect!, identity, executorItem,
                        recoveryGrants.Length, token, restoredAuditSource: null).ConfigureAwait(false), token).ConfigureAwait(false);
                DateTimeOffset settledAt = DateTimeOffset.UtcNow;
                WorksPlatformMetricPoint? clear = null;
                await WaitAsync(() => Task.FromResult((clear = telemetry!.Points.FirstOrDefault(point => IsAlertClearAfter(point, settledAt))) is not null), token).ConfigureAwait(false);
                telemetry!.Failures.ShouldBeEmpty();
                await EvidenceAsync("durable-recovery-alert-export-and-clear", telemetry.Points, token).ConfigureAwait(false);
                await EvidenceAsync("recovery-alert-post-settlement-clear", new { settledAt, clear }, token).ConfigureAwait(false);
            }

            await WaitForNamedProjectionLifecycleIdleAsync(app, tenant, recoveryGrants, token).ConfigureAwait(false);
            if (subscriberProof is not null)
                await subscriberProof.RetainAsync(app, isolation.RedisEndpoint, token).ConfigureAwait(false);
        }, configure, "WorksSdkReminderActor", schedulerVolumeName: isolation.SchedulerVolumeName, certificateDirectory: isolation.CertificateDirectory,
            developmentCatalogProfilePath: WorksAppHostSelection.IsPlatform ? isolation.DevelopmentCatalogProfilePath : null).ConfigureAwait(true);

        if (WorksAppHostSelection.IsPlatform)
        {
            using WorksPlatformBinarySnapshot binaries = WorksPlatformBinarySnapshot.Capture(WorksPlatformRollbackChecks.RuntimeBinaryHashes());
            IReadOnlyDictionary<string, string> runtimeHashes = binaries.Hashes;
            IReadOnlyDictionary<string, string> fleet = await isolation.CaptureFleetAsync(ct).ConfigureAwait(true);
            // Platform trust is run-scoped: the stopped host removed its issuer child from the configured parent,
            // so the fleet carries no credential bytes and the rollback host issues its own trust.
            fleet.Keys.Where(relative => relative.StartsWith("certificates" + Path.DirectorySeparatorChar, StringComparison.Ordinal)).ShouldBeEmpty();
            await EvidenceAsync("complete-platform-fleet-snapshot", new { fleet, runtimeHashes, schedulerVolume = isolation.SchedulerVolumeName }, ct).ConfigureAwait(true);
            key = string.Empty;
            digestKey = string.Empty;
            await isolation.RestoreFleetAsync(ct).ConfigureAwait(true);
            // Re-observe the restored stopped fleet independently of the snapshot variables.
            IReadOnlyDictionary<string, string> restoredFleet = await isolation.ObserveFleetAsync(ct).ConfigureAwait(true);
            (key, digestKey) = await isolation.ReadRestoredAuthorityAsync(ct).ConfigureAwait(true);
            rsa.ImportPkcs8PrivateKey(Convert.FromBase64String(key), out _);
            binaries.Restore();
            WorksPlatformRollbackChecks.RuntimeBinaryHashes().OrderBy(pair => pair.Key).ShouldBe(runtimeHashes.OrderBy(pair => pair.Key));
            await WorksAppHostSmokeHarness.WithAppHostAsync(ct, async (app, client, _sidecar, token) =>
            {
                IReadOnlyDictionary<string, string> restoredRuntimeHashes = WorksPlatformRollbackChecks.RuntimeBinaryHashes();
                restoredRuntimeHashes.OrderBy(pair => pair.Key).ShouldBe(runtimeHashes.OrderBy(pair => pair.Key));
                IReadOnlyList<string> verifiedConfiguration = await isolation.VerifyRestoredConfigurationAsync(token, sdkRunning: true).ConfigureAwait(false);
                object convergence = await WorksPlatformRollbackChecks.VerifyAsync(app, client, rsa, tenant, resumeParent, resumedEffect!, identity, executorItem,
                    recoveryGrants.Length, token, restoredAuditSource: resumeChildSource).ConfigureAwait(false);
                int dateResumed = await WorksAppHostSmokeHarness.CountResumedAsync(client, tenant, dateItem, token).ConfigureAwait(false);
                int childCancelled = await CountAsync(client, tenant, childId, nameof(WorkItemCancelled), token).ConfigureAwait(false);
                int childExpired = await CountAsync(client, tenant, expiryItem, nameof(WorkItemExpired), token).ConfigureAwait(false);
                dateResumed.ShouldBe(1);
                childCancelled.ShouldBe(1);
                childExpired.ShouldBe(1);
                object subscriberRetry = await subscriberProof.ShouldNotBeNull().RetryAsync(
                    app, isolation.RedisEndpoint, tenant, rsa, token).ConfigureAwait(false);
                (await CountAsync(client, tenant, executorItem, nameof(WorkItemCreated), token).ConfigureAwait(false)).ShouldBe(1);
                await EvidenceAsync("complete-restore-retained-host-query-and-receipt-replay", new
                {
                    convergence, fleet = restoredFleet, runtimeHashes = restoredRuntimeHashes, dateResumed, childCancelled, childExpired, subscriberRetry,
                    restoredConfigurationVerified = verifiedConfiguration.Count > 0, verifiedConfigurationFiles = verifiedConfiguration,
                    restoredConfiguration = "captured compatible SDK configuration and receiver policy; retained Works AppHost binary",
                }, token).ConfigureAwait(false);
            }, configure, "WorksSdkReminderActor", schedulerVolumeName: isolation.SchedulerVolumeName,
                certificateDirectory: isolation.CertificateDirectory, useRetainedHost: true).ConfigureAwait(true);
        }
    }

    private static async Task EvidenceAsync(string phase, object state, CancellationToken token)
    {
        if (Environment.GetEnvironmentVariable("WORKS_SDK_PROOF_EVIDENCE_PATH") is { Length: > 0 } path)
            await File.AppendAllTextAsync(path, JsonSerializer.Serialize(new { phase, state }) + Environment.NewLine, token).ConfigureAwait(false);
    }

    /// <summary>Accepts unchanged policy lines or the exact optional component-watch opt-out without normalizing YAML indentation.</summary>
    /// <param name="committed">The committed Dapr configuration lines.</param>
    /// <param name="copy">The candidate fixture configuration lines.</param>
    /// <returns>Whether the copy preserves every committed line and changes only the permitted feature block.</returns>
    internal static bool IsProtectedDaprConfigCopy(string[] committed, string[] copy)
    {
        if (copy.SequenceEqual(committed, StringComparer.Ordinal)) return true;
        int spec = Array.IndexOf(committed, "spec:");
        if (spec < 0) return false;
        string[] permitted = [.. committed.Take(spec + 1), "  features:", "    - name: HotReload", "      enabled: false", .. committed.Skip(spec + 1)];
        return copy.SequenceEqual(permitted, StringComparer.Ordinal);
    }

    /// <summary>
    /// The finite synthetic process profile's supported retained sources: the five-child cascade fixture's eleven sources
    /// plus one executor-visible source for delegated queries. SDK validation couples it with the operation timeout,
    /// source quantum and freshness window configured in <see cref="Configure"/>: the quantum must cover
    /// (4 + 5 x 5 effects) x 1.97 s = 57.13 s, and twelve sources x (2 x 57.13 s + 16 x 1.97 s) plus twelve catalog reads and one
    /// ten-second interval, 1,783 s, must fit within the 30-minute window less one interval.
    /// </summary>
    internal const int SupportedCandidates = 12;

    internal static void Configure(IDistributedApplicationTestingBuilder builder, string key, string digestKey, string componentPath, string redisEndpoint,
        IReadOnlyList<ProcessSource> recoveryGrants, Uri? telemetryEndpoint = null, WorksPlatformIdentityFixture? identity = null,
        bool allowLegacyTreeSetup = false)
    {
        bool retainedRollback = WorksAppHostSelection.IsPlatform && Environment.GetEnvironmentVariable("WORKS_PLATFORM_ROOT") is { Length: > 0 } selectedPlatform
            && Path.GetFullPath(builder.AppHostDirectory) != Path.GetFullPath(selectedPlatform);
        // On an actual Platform start the fixture sets no key Platform composes for that resource, even to an equal value.
        // The retained rollback host and the ordinary consumer lane keep their fixture values.
        bool platformTarget = WorksAppHostSelection.IsPlatform && !retainedRollback;
        if (retainedRollback && Environment.GetEnvironmentVariable("WORKS_PLATFORM_ROOT") is { Length: > 0 } platformRoot)
        {
            // A deliberate rollback restores the captured compatible receiver policy beside the retained
            // host binary. It never mutates the historical AppHost or its checked-in policy files.
            foreach (IDaprSidecarResource sidecar in builder.Resources.OfType<ProjectResource>()
                .SelectMany(project => project.Annotations.OfType<DaprSidecarAnnotation>().Select(annotation => annotation.Sidecar)))
            {
                DaprSidecarOptionsAnnotation original = sidecar.Annotations.OfType<DaprSidecarOptionsAnnotation>().Single();
                string policyName = Path.GetFileName(original.Options.Config!);
                // The archived fleet on SDK 7.2.0 has only one authenticated replay receiver.
                // Granting its Operations caller a second, nonexistent receiver blocks catalog activation.
                bool singleSubscriber = policyName == "accesscontrol.works.yaml"
                    && typeof(Hexalith.EventStore.Client.Subscriptions.EventStoreDomainEventsOptions).Assembly.GetName().Version == new Version(7, 2, 0, 0);
                string restoredPolicy = singleSubscriber
                    ? Path.Combine(platformRoot, "DaprComponents", "retained", policyName)
                    : Path.Combine(platformRoot, "DaprComponents", policyName);
                File.Exists(restoredPolicy).ShouldBeTrue();
                sidecar.Annotations.Remove(original);
                sidecar.Annotations.Add(new DaprSidecarOptionsAnnotation(original.Options with { Config = restoredPolicy }));
            }
            if (!builder.Resources.Any(resource => resource.Name == "configstore"))
            {
                IResourceBuilder<IDaprComponentResource> configStore = builder.AddDaprComponent("configstore", "configuration.redis",
                    new DaprComponentOptions { LocalPath = Path.Combine(platformRoot, "DaprComponents", "configstore.yaml") });
                ProjectResource gateway = builder.Resources.OfType<ProjectResource>().Single(resource => resource.Name == "eventstore");
                builder.CreateResourceBuilder(gateway.Annotations.OfType<DaprSidecarAnnotation>().Single().Sidecar).WithReference(configStore);
            }
        }
        if (WorksAppHostSelection.IsPlatform && !retainedRollback)
        {
            WorksPlatformAppChannelTokens.Configure(builder, componentPath);
        }
        if (retainedRollback)
        {
            // Canonical Platform already owns immutable private ACL copies and exports them with
            // catalog custody. Only the retained rollback fixture needs its historical copy seam.
            string policyDirectory = Path.Combine(Path.GetDirectoryName(componentPath)!, "receiver-policies");
            Directory.CreateDirectory(policyDirectory);
            foreach (IDaprSidecarResource sidecar in builder.Resources.OfType<ProjectResource>()
                .SelectMany(project => project.Annotations.OfType<DaprSidecarAnnotation>().Select(annotation => annotation.Sidecar)))
            {
                DaprSidecarOptionsAnnotation annotation = sidecar.Annotations.OfType<DaprSidecarOptionsAnnotation>().Single();
                string policy = Path.Combine(policyDirectory, Path.GetFileName(annotation.Options.Config!));
                if (!File.Exists(policy)) File.Copy(annotation.Options.Config!, policy);
                string[] resourcePaths = [.. annotation.Options.ResourcesPaths.Select(original =>
                {
                    string destination = Path.Combine(policyDirectory, Path.GetFileName(original));
                    if (!Directory.Exists(destination))
                    {
                        Directory.CreateDirectory(destination);
                        foreach (string file in Directory.EnumerateFiles(original)) File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
                    }
                    return destination;
                })];
                sidecar.Annotations.Remove(annotation);
                sidecar.Annotations.Add(new DaprSidecarOptionsAnnotation(annotation.Options with { Config = policy, ResourcesPaths = resourcePaths.ToImmutableHashSet(StringComparer.Ordinal) }));
            }
        }
        // An opt-in process-local configuration copy can disable component file watching when the shared
        // host has exhausted inotify. The fixture never changes its committed ACL, mTLS, or Dapr resources.
        if (Environment.GetEnvironmentVariable("WORKS_SDK_PROOF_DAPR_CONFIG_DIRECTORY") is { Length: > 0 } configDirectory)
        {
            configDirectory = Path.GetFullPath(configDirectory);
            IDaprSidecarResource[] sidecars = [.. builder.Resources.OfType<ProjectResource>()
                .SelectMany(project => project.Annotations.OfType<DaprSidecarAnnotation>().Select(annotation => annotation.Sidecar))];
            sidecars.ShouldNotBeEmpty();
            foreach (IDaprSidecarResource sidecar in sidecars)
            {
                sidecar.TryGetLastAnnotation<DaprSidecarOptionsAnnotation>(out var annotation).ShouldBeTrue();
                DaprSidecarOptions options = annotation.ShouldNotBeNull().Options;
                string committed = options.Config.ShouldNotBeNull("The sidecar has no committed Dapr configuration to replace.");
                string config = Path.Combine(configDirectory, Path.GetFileName(committed));
                File.Exists(config).ShouldBeTrue($"Missing Dapr configuration copy '{config}'.");
                // YAML indentation determines whether the ACL remains under spec. Preserve every original
                // line exactly and admit only the correctly indented HotReload block immediately after spec.
                IsProtectedDaprConfigCopy(File.ReadAllLines(committed), File.ReadAllLines(config)).ShouldBeTrue(
                    $"'{config}' differs from the committed '{committed}' beyond the HotReload opt-out.");
                sidecar.Annotations.Remove(annotation);
                sidecar.Annotations.Add(new DaprSidecarOptionsAnnotation(options with { Config = config }));
            }
        }
        if (WorksAppHostSelection.IsPlatform)
            WorksPlatformResiliencyOverlay.Apply(builder, componentPath);
        foreach (DaprComponentResource component in builder.Resources.OfType<DaprComponentResource>())
        {
            if (component.Options?.LocalPath is not { } original || component.Name is not ("statestore" or "pubsub" or "configstore")) continue;
            string componentDirectory = Path.Combine(Path.GetDirectoryName(componentPath)!, "sidecar-components", component.Name);
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(componentDirectory);
            else Directory.CreateDirectory(componentDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            string replacement = Path.Combine(componentDirectory, component.Name + ".yaml");
            CaptureComponentConfiguration(component.Name == "statestore" ? componentPath : original, replacement, redisEndpoint, WorksAppHostSelection.IsPlatform);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(replacement, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            // Aspire constructs this init-only option before the testing callback; replace its
            // public option on the fixture model before BuildAsync, without editing production files.
            typeof(DaprComponentResource).GetProperty(nameof(DaprComponentResource.Options))!
                .SetValue(component, new DaprComponentOptions { LocalPath = replacement });
        }
        // Runtime-only source executables must identify the same producer version as the
        // published proof consumer; MinVer otherwise derives the preceding repository tag.
        // Platform composes DOTNET_ENVIRONMENT on every Works preview resource, and the SDK launch profiles supply
        // ASPNETCORE_ENVIRONMENT, so only the retained host receives the fixture's environment selection.
        if (WorksAppHostSelection.IsPlatform)
            foreach (ProjectResource sourceProject in builder.Resources.OfType<ProjectResource>())
            {
                IResourceBuilder<ProjectResource> source = builder.CreateResourceBuilder(sourceProject).WithEnvironment("MinVerVersionOverride", WorksSdkProofProducer.Version);
                if (retainedRollback)
                    source.WithEnvironment("DOTNET_ENVIRONMENT", "Development").WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development");
            }
        string assembly = typeof(WorksSdkProofHostingStartup).Assembly.Location;
        string hostingStartup = typeof(WorksSdkProofHostingStartup).Assembly.GetName().Name!;
        string callerRoot = Path.Combine(Path.GetDirectoryName(componentPath)!, "proof-callers");
        string callerSession = Guid.NewGuid().ToString("N");
        if (WorksAppHostSelection.IsPlatform)
        {
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(callerRoot);
            else Directory.CreateDirectory(callerRoot, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        if (WorksAppHostSelection.IsPlatform)
        {
            string adminDirectory = Path.Combine(callerRoot, "eventstore-admin-" + callerSession);
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(adminDirectory);
            else Directory.CreateDirectory(adminDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            builder.CreateResourceBuilder(builder.Resources.OfType<ProjectResource>().Single(resource => resource.Name == "eventstore-admin"))
                .WithEnvironment(context => ExtendEnvironmentList(context.EnvironmentVariables, "ASPNETCORE_HOSTINGSTARTUPASSEMBLIES", hostingStartup, ';'))
                .WithEnvironment("WORKS_SDK_PROOF", "1").WithEnvironment("WORKS_SDK_PROOF_ROLE", "eventstore-admin")
                .WithEnvironment("WORKS_SDK_PROOF_KEY", key)
                .WithEnvironment(WorksAdminProofProtocol.DirectoryKey, adminDirectory).WithEnvironment(WorksAdminProofProtocol.SessionKey, callerSession)
                .WithEnvironment("WORKS_PLATFORM_RECOVERY_GRANTS", JsonSerializer.Serialize(recoveryGrants));
        }
        foreach (ProjectResource resource in builder.Resources.OfType<ProjectResource>()
            .Where(resource => resource.Name is "works" or "works-ha" or "eventstore" or "eventstore-operations"))
        {
            IResourceBuilder<ProjectResource> target = builder.CreateResourceBuilder(resource);
            target.WithEnvironment("HexalithEventStoreVersion", WorksSdkProofProducer.Version);
            if (WorksSdkProofProducer.Version.Contains("-story415.", StringComparison.Ordinal))
                target.WithEnvironment("RestoreAdditionalProjectSources", Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "../../.artifacts/story-4-15/feed")));
            // Platform and proof hosting startups resolve from the ordinary declared dependency closure.
            // Platform remains first and its WORKS_PLATFORM_RUNTIME gate still executes in the live process.
            if (!WorksAppHostSelection.IsPlatform)
                target.WithEnvironment(context => ExtendEnvironmentList(context.EnvironmentVariables, "DOTNET_STARTUP_HOOKS", assembly, Path.PathSeparator));
            string proofRole = resource.Name switch
            {
                "eventstore" => "eventstore",
                "eventstore-operations" => "operations",
                _ => "works",
            };
            target.WithEnvironment(context => ExtendEnvironmentList(context.EnvironmentVariables, "ASPNETCORE_HOSTINGSTARTUPASSEMBLIES", hostingStartup, ';'))
                .WithEnvironment("WORKS_SDK_PROOF", "1").WithEnvironment("WORKS_SDK_PROOF_ROLE", proofRole)
                .WithEnvironment("WORKS_SDK_PROOF_KEY", key);
            if (WorksAppHostSelection.IsPlatform)
            {
                WorksAppHostSmokeHarness.BindPlatformCommandSigningKey(key);
                string callerDirectory = Path.Combine(callerRoot, resource.Name + "-" + callerSession);
                if (OperatingSystem.IsWindows()) Directory.CreateDirectory(callerDirectory);
                else Directory.CreateDirectory(callerDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                target.WithEnvironment(WorksCatalogFirstChanceObserver.PathKey, Path.Combine(callerDirectory, "catalog-exceptions.json"));
                if (resource.Name == "eventstore")
                {
                    string ownerPath = Path.Combine(Path.GetDirectoryName(componentPath)!, WorksFleetQuiescence.OwnerName);
                    if (File.Exists(ownerPath)) target.WithEnvironment(WorksFleetQuiescence.OwnerEnvironment, ownerPath);
                    target.WithEnvironment(WorksProofCallerProtocol.DirectoryKey, callerDirectory).WithEnvironment(WorksProofCallerProtocol.SessionKey, callerSession);
                }
                else if (resource.Name is "works" or "works-ha")
                {
                    target.WithEnvironment(WorksProofRuntimeInventoryService.PathKey, Path.Combine(callerDirectory, "runtime-inventory.json"))
                        .WithEnvironment(WorksReminderPhaseDiagnostics.PathKey, Path.Combine(callerDirectory, "reminder-phases.json"));
                    if (resource.Name == "works")
                    {
                        string reminderDirectory = Path.Combine(callerDirectory, "reminders");
                        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(reminderDirectory);
                        else Directory.CreateDirectory(reminderDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                        target.WithEnvironment(WorksReminderProofProtocol.DirectoryKey, reminderDirectory)
                            .WithEnvironment(WorksReminderProofProtocol.SessionKey, callerSession);
                        string effectsDirectory = Path.Combine(callerDirectory, "trusted-effects");
                        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(effectsDirectory);
                        else Directory.CreateDirectory(effectsDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                        target.WithEnvironment(WorksTrustedEffectProofProtocol.DirectoryKey, effectsDirectory)
                            .WithEnvironment(WorksTrustedEffectProofProtocol.SessionKey, callerSession);
                        if (allowLegacyTreeSetup && !retainedRollback)
                        {
                            string legacyDirectory = Path.Combine(callerDirectory, "legacy-tree");
                            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(legacyDirectory);
                            else Directory.CreateDirectory(legacyDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                            target.WithEnvironment(WorksLegacyTreeProofService.DirectoryKey, legacyDirectory)
                                .WithEnvironment(WorksLegacyTreeProofService.SessionKey, callerSession);
                        }
                    }
                }
            }
            if (resource.Name is "works" or "works-ha")
            {
                if (allowLegacyTreeSetup && !retainedRollback)
                {
                    target.WithEnvironment(WorksLegacyTreeProofService.FlagKey, "1");
                    if (!WorksAppHostSelection.IsPlatform && resource.Name == "works")
                    {
                        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(callerRoot);
                        else Directory.CreateDirectory(callerRoot, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                        string legacyDirectory = Path.Combine(callerRoot, "legacy-tree-" + callerSession);
                        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(legacyDirectory);
                        else Directory.CreateDirectory(legacyDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                        target.WithEnvironment(WorksLegacyTreeProofService.DirectoryKey, legacyDirectory)
                            .WithEnvironment(WorksLegacyTreeProofService.SessionKey, callerSession);
                    }
                }
                if (WorksAppHostSelection.IsPlatform)
                {
                    // No coordinator query authority: the live queries are delegated Executor queries under the host's
                    // composed gateway workload, resolved through the test-only Parties identity below.
                    target.WithEnvironment("WORKS_PLATFORM_PARITY", "1")
                        .WithEnvironment("WORKS_PLATFORM_RECOVERY_GRANTS", JsonSerializer.Serialize(recoveryGrants))
                        .WithEnvironment("EventStore__Processes__DiscoveryPageSize", "3");
                    // Platform composes the works workload callers. Only the retained host, which composes its SDK
                    // default, receives the captured compatible Platform caller set as part of the restored fleet.
                    if (retainedRollback)
                        target.WithEnvironment("Authentication__Workload__AllowedCallers__0", "eventstore")
                            .WithEnvironment("Authentication__Workload__AllowedCallers__1", "eventstore-admin")
                            .WithEnvironment("EventStore__SubscriberDelivery__DevelopmentOperationsAppId", "eventstore-operations");
                    if (telemetryEndpoint is not null)
                        target.WithEnvironment("OTEL_EXPORTER_OTLP_ENDPOINT", telemetryEndpoint.AbsoluteUri.TrimEnd('/'))
                            .WithEnvironment("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf")
                            .WithEnvironment("OTEL_METRIC_EXPORT_INTERVAL", "1000");
                }
                // Platform composes both SDK modes on its works host, and the HA replica mirrors them.
                if (!platformTarget)
                    target.WithEnvironment("Works__Recovery__UseSdkRuntime", "true").WithEnvironment("Works__Projection__UseSdkDelivery", "true");
                // Test-only Parties identity setup for delegated Executor queries; neither host composes it.
                if (identity is not null)
                    target.WithEnvironment("Works__Query__PartiesGatewayBaseAddress", identity.Endpoint.AbsoluteUri)
                        .WithEnvironment("Works__Query__PartiesGatewayBearerToken", identity.ServiceBearer);
                ConfigureRecoveryProfile(target);
            }
            else if (resource.Name == "eventstore")
            {
                // Rate limits stay the selected host's own composition: Platform composes explicit development/test
                // limits, and the retained host keeps its proof-topology limits.
                target.WithEnvironment("Version", WorksSdkProofProducer.Version);
                if (!WorksAppHostSelection.IsPlatform)
                    target.WithEnvironment("EventStore__IdempotencyAdmission__Enabled", "true")
                        .WithEnvironment("EventStore__IdempotencyAdmission__ActiveDigestKeyVersion", "story415")
                        .WithEnvironment("EventStore__IdempotencyAdmission__DigestKeys__story415", digestKey);
            }
            else if (resource.Name == "eventstore-operations" && retainedRollback)
            {
                target.WithEnvironment("EventStoreOperations__IsolatedSubscriberRecovery", "true")
                    .WithEnvironment("EventStoreOperations__MaxBodyBytes", "1572864");
            }
        }
        if (retainedRollback)
        {
            WorksRetainedCatalogEnrollment.Configure(builder, Path.Combine(Path.GetDirectoryName(componentPath)!, "development-catalog-profile.json"), redisEndpoint);
            // Match canonical ordering: SDK reuses its own real generated bindings during
            // enrollment, then observes these captured app/sidecar values at BeforeStart.
            WorksPlatformAppChannelTokens.Configure(builder, componentPath);
        }
    }

    /// <summary>Applies the finite twelve-source synthetic recovery profile to each Works fixture host.</summary>
    /// <param name="target">The primary or replica Works resource receiving the fixture profile.</param>
    internal static void ConfigureRecoveryProfile(IResourceBuilder<ProjectResource> target)
    {
        ArgumentNullException.ThrowIfNull(target);
        // Platform catalog-bound RSA stream reads for one parent history plus five child
        // Cancel translations complete around 2s. The 1.97s slice cancelled that unit at the
        // operation deadline; 4s admits it. Twelve-source freshness then exceeds the 30-minute
        // SDK ceiling, so proof hosting replaces process option validation for that check only.
        target.WithEnvironment("Logging__LogLevel__Hexalith.EventStore.DomainService.ReminderReconciler", "Information")
            .WithEnvironment("Logging__LogLevel__Hexalith.Works.Recovery.WorksProcessTranslator", "Debug")
            .WithEnvironment("EventStore__Reminders__ReconciliationInterval", "00:00:20")
            .WithEnvironment("EventStore__Reminders__CatalogOperationTimeout", "00:00:03")
            .WithEnvironment("EventStore__Reminders__CatalogServiceBudget", "00:00:30")
            .WithEnvironment("EventStore__Processes__ReconciliationInterval", "00:00:10")
            .WithEnvironment("Works__Recovery__ContextReadTimeout", "00:00:02")
            .WithEnvironment("EventStore__Processes__RetryLimit", "10")
            .WithEnvironment("EventStore__Processes__SupportedCandidateCount", SupportedCandidates.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .WithEnvironment("EventStore__Processes__OperationTimeout", WorksAppHostSelection.IsPlatform ? "00:00:04" : "00:00:01.9700000")
            .WithEnvironment("EventStore__Processes__LeaseDuration", "00:00:30")
            .WithEnvironment("EventStore__Processes__SourceServiceQuantum", WorksAppHostSelection.IsPlatform ? "00:01:56" : "00:00:57.1300000")
            .WithEnvironment("EventStore__Processes__ReadinessMaxAge", "00:30:00");
    }

    /// <summary>Appends a value to a composed list variable without replacing what the selected host composed.</summary>
    /// <param name="environment">The resource environment being composed.</param>
    /// <param name="name">The list variable.</param>
    /// <param name="value">The value to append once.</param>
    /// <param name="separator">The variable's list separator.</param>
    internal static void ExtendEnvironmentList(IDictionary<string, object> environment, string name, string value, char separator)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (!environment.TryGetValue(name, out object? current) || current is string { Length: 0 })
        {
            environment[name] = value;
            return;
        }

        if (current is not string composed)
            throw new InvalidOperationException(name + " must be a composed string list before the proof can extend it.");
        string[] entries = composed.Split(separator);
        if (entries.Any(entry => entry.Trim().Length == 0))
            throw new InvalidOperationException(name + " contains an empty list entry.");
        if (!entries.Contains(value, StringComparer.Ordinal))
            environment[name] = composed + separator + value;
    }

    /// <summary>Captures a component once so a restored compatible policy is not rewritten by the retained host defaults.</summary>
    internal static void CaptureComponentConfiguration(string original, string destination, string redisEndpoint, bool isPlatform)
    {
        if (File.Exists(destination)) return;
        string content = File.ReadAllText(original);
        if (isPlatform) content = content.Replace("localhost:6379", redisEndpoint, StringComparison.Ordinal);
        File.WriteAllText(destination, content);
    }

    private static async Task<DaprClient> DaprAsync(DistributedApplication app, CancellationToken token, string name = "works", bool allowDegraded = false)
    {
        ResourceEvent resource;
        if (allowDegraded)
        {
            await app.ResourceNotifications.WaitForResourceAsync(name, KnownResourceStates.Running, token).ConfigureAwait(false);
            app.ResourceNotifications.TryGetCurrentState(name, out ResourceEvent? current).ShouldBeTrue();
            resource = current.ShouldNotBeNull();
        }
        else resource = await WorksAppHostTestReadiness.WaitForResourceHealthyAsync(app, name, token, token).ConfigureAwait(false);
        return await WorksAppHostTestReadiness.CreateSdkDaprClientAsync(app, resource, token).ConfigureAwait(false);
    }

    private static async Task<int> CountAsync(HttpClient client, string tenant, string item, string type, CancellationToken token)
    {
        int count = -1;
        await WaitAsync(async () =>
        {
            count = await ReadCountAttemptAsync(client, tenant, item, type, token).ConfigureAwait(false);
            return count >= 0;
        }, token).ConfigureAwait(false);
        return count;
    }

    private static async Task<int> ReadCountAttemptAsync(HttpClient client, string tenant, string item, string type, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/streams/read")
        {
            Content = JsonContent.Create(new { tenant, domain = "work", aggregateId = item, fromSequence = 0L, pageSize = 100 }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", WorksAppHostSmokeHarness.MintToken(tenant));
        using HttpResponseMessage response = await client.SendAsync(request, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            string detail = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            if ((int)response.StatusCode == 503 && (detail.Contains("unavailable", StringComparison.OrdinalIgnoreCase) || detail.Contains("not_ready", StringComparison.OrdinalIgnoreCase))) return -1;
            throw new InvalidOperationException($"Stream evidence failed {(int)response.StatusCode}: {detail}");
        }
        JsonElement page = await response.Content.ReadFromJsonAsync<JsonElement>(token).ConfigureAwait(false);
        return page.GetProperty("events").EnumerateArray().Count(value => value.GetProperty("eventTypeName").GetString()!.Split('.').Last() == type);
    }

    /// <summary>
    /// Waits for a recovery alert point the collector received strictly after the phase observed the Degraded state.
    /// The Platform publisher starts Unavailable and exports alert=1 before any health publish, so an earlier point
    /// would prove no reaction to the degradation.
    /// </summary>
    /// <param name="telemetry">The owned loopback collector.</param>
    /// <param name="degradedObservedAt">When the phase observed the Degraded state.</param>
    /// <param name="token">The test cancellation token.</param>
    /// <returns>The first qualifying raised point.</returns>
    private static async Task<WorksPlatformMetricPoint> WaitForAlertRaisedAfterAsync(WorksPlatformTelemetryCollector telemetry, DateTimeOffset degradedObservedAt,
        CancellationToken token)
    {
        WorksPlatformMetricPoint? raised = null;
        ulong observedNanoseconds = checked((ulong)(degradedObservedAt - DateTimeOffset.UnixEpoch).Ticks * 100UL);
        await WaitAsync(() => Task.FromResult((raised = telemetry.Points.FirstOrDefault(point => point.Name == "eventstore.domain.recovery.alert"
            && point.Value == 1 && point.ReceivedAt > degradedObservedAt && point.UnixTimeNanoseconds > observedNanoseconds)) is not null), token).ConfigureAwait(false);
        return raised!;
    }

    /// <summary>
    /// Waits until named <c>works-runtime-v3</c> delivery has released every lifecycle row for
    /// <paramref name="sources"/>. Disposal while a row is <c>Delivering</c> leaves the five-minute
    /// lease in the retained state store, and the next host then stays readiness-degraded until that
    /// lease expires. The platform gate's startup budget is shorter than the lease.
    /// </summary>
    /// <param name="app">The running topology whose EventStore sidecar owns the lifecycle actors.</param>
    /// <param name="tenant">The tenant that owns the sources.</param>
    /// <param name="sources">The aggregates whose delivery leases must be absent or idle.</param>
    /// <param name="token">The test cancellation token.</param>
    private static async Task WaitForNamedProjectionLifecycleIdleAsync(
        DistributedApplication app,
        string tenant,
        IReadOnlyList<ProcessSource> sources,
        CancellationToken token)
    {
        using var idleDeadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        idleDeadline.CancelAfter(TimeSpan.FromMinutes(4));
        ResourceEvent gateway = await WorksAppHostTestReadiness.WaitForResourceHealthyAsync(app, "eventstore", idleDeadline.Token, token).ConfigureAwait(false);
        using HttpClient actorState = await WorksAppHostTestReadiness.CreateDaprClientAsync(app, gateway, "EventStore", token).ConfigureAwait(false);
        string[] actorIds = NamedProjectionActorIds(sources);
        int consecutiveIdle = 0;
        try
        {
            await WaitAsync(async () =>
            {
                bool idle = await IsNamedProjectionLifecycleIdleAsync(actorState, actorIds, idleDeadline.Token).ConfigureAwait(false);
                consecutiveIdle = idle ? consecutiveIdle + 1 : 0;
                return consecutiveIdle >= 5;
            }, idleDeadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            await EvidenceAsync("named-projection-lifecycle-not-idle-before-restart", new { tenant, actorIds, consecutiveIdle }, token).ConfigureAwait(false);
            throw;
        }
    }

    private static string[] NamedProjectionActorIds(IReadOnlyList<ProcessSource> sources)
        => [.. sources.Select(source =>
            $"{new AggregateIdentity(source.Tenant, source.Domain, source.Aggregate).ActorId}:{WorksReadModelKeys.RuntimeFamily}")
            .Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// Reads phase and revision in one SDK actor turn. An untouched actor reports Idle at revision zero,
    /// so at least one positive revision must corroborate the scope before it can settle.
    /// </summary>
    private static async Task<bool> IsNamedProjectionLifecycleIdleAsync(
        HttpClient actorClient, IReadOnlyList<string> actorIds, CancellationToken token)
    {
        bool observedRevision = false;
        foreach (string actorId in actorIds)
        {
            string route = $"v1.0/actors/{ProjectionLifecycleActor.ActorTypeName}/{Uri.EscapeDataString(actorId)}"
                + $"/method/{nameof(IProjectionLifecycleActor.ReadSnapshotAsync)}";
            using HttpResponseMessage response = await actorClient.PutAsync(route, null, token).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.InternalServerError or HttpStatusCode.ServiceUnavailable)
                return false;

            response.EnsureSuccessStatusCode();
            if (response.StatusCode != HttpStatusCode.OK)
                return false;

            ProjectionLifecycleSnapshot? snapshot = await response.Content.ReadFromJsonAsync<ProjectionLifecycleSnapshot>(LifecycleSnapshotJson, token)
                .ConfigureAwait(false);
            if (snapshot is not { Phase: ProjectionLifecyclePhase.Idle, Revision: >= 0 })
                return false;
            observedRevision |= snapshot.Revision > 0;
        }

        return observedRevision;
    }

    private static async Task WaitAsync(Func<Task<bool>> condition, CancellationToken token, TimeSpan? pollInterval = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        // A busy runner can spend longer than two minutes before a sweep records the expected state.
        deadline.CancelAfter(TimeSpan.FromMinutes(4));
        TimeSpan interval = pollInterval ?? TimeSpan.FromMilliseconds(100);
        while (!await condition().WaitAsync(deadline.Token).ConfigureAwait(false))
            await Task.Delay(interval, deadline.Token).ConfigureAwait(false);
    }

    /// <summary>
    /// Waits until the source retains one effect for <paramref name="expectedSequence"/>.
    /// A checkpoint at that sequence means the effect was consumed and will not appear later.
    /// </summary>
    private static async Task WaitForRetainedPlanAsync(IReadModelStore store, ProcessSource source, long expectedSequence, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(4));
        ProcessSourceState? state = null;
        while (true)
        {
            try
            {
                state = (await store.GetAsync<ProcessSourceState>("statestore", ProcessStateKeys.Source(source), deadline.Token)
                    .WaitAsync(deadline.Token).ConfigureAwait(false)).Value;
                if (state?.PendingPlan?.Sequence == expectedSequence && state.PendingPlan.Effects.Count == 1)
                    return;
                if (state is { Checkpoint: var checkpoint } && checkpoint >= expectedSequence && state.PendingPlan is null)
                {
                    throw new InvalidOperationException(
                        $"Process source {source.Aggregate} checkpointed sequence {checkpoint} without retaining the plan. Status={state.Status} Reason={state.ReasonCode}.");
                }
                await Task.Delay(100, deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new TimeoutException(
                    $"Process source {source.Aggregate} did not retain a plan for sequence {expectedSequence}. Checkpoint={state?.Checkpoint} Status={state?.Status} Reason={state?.ReasonCode} PendingSequence={state?.PendingPlan?.Sequence} PendingEffects={state?.PendingPlan?.Effects.Count.ToString() ?? "none"}.");
            }
        }
    }

    /// <summary>
    /// Retries state reads and writes while the shared Dapr state-store circuit breaker is open.
    /// Fault injection in this proof trips that breaker for every key, not only the fault key.
    /// </summary>
    private sealed class OpenCircuitRetryStore(IReadModelStore inner) : IReadModelStore, IReadModelBatchStore
    {
        public Task<ReadModelEntry<TValue>> GetAsync<TValue>(string storeName, string key, CancellationToken cancellationToken = default)
            where TValue : class
            => Retry(() => inner.GetAsync<TValue>(storeName, key, cancellationToken), cancellationToken);

        public Task SaveAsync<TValue>(string storeName, string key, TValue value, CancellationToken cancellationToken = default)
            where TValue : class
            => Retry(async () =>
            {
                await inner.SaveAsync(storeName, key, value, cancellationToken).ConfigureAwait(false);
                return true;
            }, cancellationToken);

        public Task<bool> TrySaveAsync<TValue>(string storeName, string key, TValue value, string etag, CancellationToken cancellationToken = default)
            where TValue : class
            => Retry(() => inner.TrySaveAsync(storeName, key, value, etag, cancellationToken), cancellationToken);

        public Task<ReadModelBatchResult> ExecuteAsync(ReadModelBatch batch, CancellationToken cancellationToken = default)
            => Retry(() => ((IReadModelBatchStore)inner).ExecuteAsync(batch, cancellationToken), cancellationToken);

        private static async Task<T> Retry<T>(Func<Task<T>> action, CancellationToken cancellationToken)
        {
            const int attempts = 20;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    return await action().ConfigureAwait(false);
                }
                catch (Exception exception) when (
                    attempt < attempts
                    && exception.ToString().Contains("circuit breaker is open", StringComparison.OrdinalIgnoreCase))
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }
}
