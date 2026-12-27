using System.Text.Json;

using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Client.Processes;
using Hexalith.EventStore.Client.Reminders;
using Hexalith.EventStore.Client.Effects;
using Hexalith.EventStore.Contracts.Effects;
using Hexalith.EventStore.Contracts.Reminders;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Server.Aggregates;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.Parties.Client.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.Testing.Fakes;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.Models;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Projections;
using Hexalith.Works.Projections.SharedRebuild;
using Hexalith.Works.Queries;
using Hexalith.Works.Reactor;
using Hexalith.Works.Recovery;
using Hexalith.Works.Reminders;
using Hexalith.Works.Runtime;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;
using Shouldly;

namespace Hexalith.Works.IntegrationTests;

/// <summary>Exercises recovery sources against the SDK-owned runtime family and control index.</summary>
[Collection("SDK discovery admission")]
public sealed class WorksSdkRecoverySourceTests
{
    /// <summary>The SDK refuses malformed global membership before duplicate source keys can escape.</summary>
    [Theory]
    [InlineData("duplicate")]
    [InlineData("uppercase")]
    [InlineData("case-pair")]
    public async Task InvalidControlIndexTenantsAreRefusedBeforeCatalogMerge(string corruption)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var store = new InMemoryReadModelStore();
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await SeedAsync(coordinator, TenantA, "member", Suspended(TenantA, "member"));
        await SeedAsync(coordinator, TenantB, "healthy", Suspended(TenantB, "healthy"));
        string key = "shared-control-index:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(WorksReadModelKeys.RuntimeControlIndex)));
        var original = (await store.GetAsync<Dictionary<string, JsonElement>>(WorksReadModelKeys.StateStoreName, key, ct)).Value!;
        string[] tenants = corruption switch
        {
            "duplicate" => [TenantA, TenantA, TenantB],
            "uppercase" => [TenantA.ToUpperInvariant(), TenantB],
            _ => [TenantA, TenantA.ToUpperInvariant(), TenantB],
        };
        var invalid = new Dictionary<string, JsonElement>(original)
        { ["tenantIds"] = JsonSerializer.SerializeToElement(tenants) };
        await store.SaveAsync(WorksReadModelKeys.StateStoreName, key, invalid, ct);
        var error = await Should.ThrowAsync<InvalidOperationException>(() =>
            new WorksProcessSourceCatalog(new SharedProjectionEpochCoordinator(store, store)).ListAsync(null, 256, ct));
        error.Message.ShouldContain("control-index state is invalid");
        (await store.GetAsync<Dictionary<string, JsonElement>>(WorksReadModelKeys.StateStoreName, key, ct)).Value!["tenantIds"]
            .GetRawText().ShouldBe(invalid["tenantIds"].GetRawText());
        await store.SaveAsync(WorksReadModelKeys.StateStoreName, key, original, ct);
        var repaired = await new WorksProcessSourceCatalog(new SharedProjectionEpochCoordinator(store, store)).ListAsync(null, 256, ct);
        repaired.IsIncomplete.ShouldBeFalse();
        repaired.Sources.Select(source => source.Tenant).ShouldBe([TenantA, TenantB]);
    }

    /// <summary>New SDK catalogs retain partial evidence across conflict/parking while healthy tenants advance after reconstruction.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProcessCatalogReturnsHealthyMembershipAndIncompleteDegradedScopeAfterRestart(bool parking)
    {
        var store = new InMemoryReadModelStore();
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await SeedAsync(coordinator, TenantA, "pending", Suspended(TenantA, "pending"));
        await DegradeAsync(coordinator, "pending", parking);
        await SeedAsync(coordinator, TenantB, "z-healthy", Suspended(TenantB, "z-healthy"));
        var first = await new WorksProcessSourceCatalog(new SharedProjectionEpochCoordinator(store, store))
            .ListAsync(null, 1, TestContext.Current.CancellationToken);
        first.IsIncomplete.ShouldBeTrue();
        first.Sources.ShouldHaveSingleItem().Aggregate.ShouldBe("z-healthy");
        await SeedAsync(coordinator, TenantB, "a-new", Suspended(TenantB, "a-new"));
        var reconstructed = await new WorksProcessSourceCatalog(new SharedProjectionEpochCoordinator(store, store))
            .ListAsync(null, 256, TestContext.Current.CancellationToken);
        reconstructed.IsIncomplete.ShouldBeTrue();
        reconstructed.Sources.Select(source => source.Aggregate).ShouldBe(["a-new", "z-healthy"]);
        var handler = new WorkItemSharedProjectionRebuildHandler(s_sdkOptions);
        (await new SharedProjectionEpochCoordinator(store, store).GetStatusAsync(handler.CreateScope(TenantA), TestContext.Current.CancellationToken))
            .IsDegraded.ShouldBeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WrongInheritedUnitCannotReachDeliveryOrRetainedDelegation(bool recompute)
    {
        var original = WorkItemV1Catalog.Admission;
        var wrong = new Unit("hour");
        var admission = original with { ResolvedUnit = wrong,
            Digest = recompute ? ChildAdmission.ComputeDigest(original.RequestId, original.Request, wrong) : original.Digest };
        var request = original.Request;
        var parent = request.Parent.Value;
        var tenant = request.TenantId.Value;
        var page = Story48Streams.Page(tenant, parent,
            new WorkItemCreated(parent, 1, request.TenantId, request.Parent, new Obligation("parent"), new WorkItemEffort(3, new Unit("point"))),
            new ChildAdmitted(parent, 2, request.TenantId, request.Parent, admission));
        var gateway = Substitute.For<IEventStoreGatewayClient>();
        gateway.ReadWorkloadStreamAsync(Arg.Any<StreamReadRequest>(), Arg.Any<CancellationToken>()).Returns(page);
        var streams = new WorksSourceStreamReader(gateway, Options.Create(new WorksRecoveryOptions()));
        var translator = new WorksProcessTranslator(streams);
        var token = TestContext.Current.CancellationToken;
        await Should.ThrowAsync<InvalidOperationException>(() => translator.TranslateAsync(
            new ProcessSource(tenant, "work", parent), page.Events[1], token).AsTask());
        var effect = Server.Aggregates.RegistryEffectEvidence.Translate(
            new ChildAdmitted(parent, 2, request.TenantId, request.Parent, admission), 2).Single();
        var identity = new EventStore.Contracts.Effects.EffectIdentity(tenant, "work", parent, 2, effect.Kind, "work-tree", "registry", 0);
        string key = EventStore.Contracts.Effects.EffectIdentityCodec.ComputeMessageId(identity);
        var submission = new EventStore.Contracts.Effects.TrustedEffectSubmission(identity, effect.CommandType, effect.CommandPayload, key, key);
        var policy = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { [$"Works:WorkTree:Tenants:{tenant}:TopologyQuota"] = "1" }).Build();
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(Environments.Development);
        var authority = Substitute.For<IReminderDelegationTokenProvider>();
        var provider = new WorksProcessDelegationProvider(authority, streams, policy, environment);
        await Should.ThrowAsync<InvalidOperationException>(() => provider.CreateAsync(submission, page.Events[1].MessageId!, token));
        authority.ReceivedCalls().ShouldBeEmpty();
    }

    /// <summary>The Registry belongs only to process discovery for the exact tenant in the Development preview.</summary>
    [Fact]
    public async Task RegistryDiscoveryRespectsTenantPolicyAndExcludesReminderTargets()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var store = new InMemoryReadModelStore();
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await SeedAsync(coordinator, TenantA, "member", Suspended(TenantA, "member"));
        await SeedAsync(coordinator, TenantB, "member", Suspended(TenantB, "member"));
        var policy = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { [$"Works:WorkTree:Tenants:{TenantA}:TopologyQuota"] = "1" }).Build();
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(Environments.Development);
        var gateway = Substitute.For<IEventStoreGatewayClient>();
        var checkpoints = new ProcessCheckpointStore(store, Options.Create(new EventStoreProcessOptions()), TimeProvider.System);
        var registry = new ProcessSource(TenantA, "work-tree", "registry");
        StreamReadPage? page = null;
        string reason = StreamReplayReasonCodes.MissingStream;
        gateway.ReadWorkloadStreamAsync(Arg.Is<StreamReadRequest>(r => r.Tenant == TenantA && r.Domain == registry.Domain
            && r.AggregateId == registry.Aggregate && r.FromSequence == 0 && r.PageSize == 1), Arg.Any<CancellationToken>())
            .Returns(_ => page is null ? Task.FromException<StreamReadPage>(new EventStoreGatewayException(404, "missing",
                reasonCode: reason)) : Task.FromResult(page));
        var catalog = new WorksProcessSourceCatalog(coordinator, configuration: policy, environment: environment,
            gateway: gateway, checkpoints: checkpoints);
        ProcessSource[] items = [new(TenantA, "work", "member"), new(TenantB, "work", "member")];
        for (int attempt = 0; attempt <= 10; attempt++)
        {
            var idle = await catalog.ListAsync(null, 256, token);
            idle.IsIncomplete.ShouldBeFalse();
            idle.Sources.ShouldBe(items);
        }
        reason = StreamReplayReasonCodes.MissingEvent;
        var failed = await catalog.ListAsync(null, 256, token);
        failed.IsIncomplete.ShouldBeTrue();
        failed.Sources.ShouldBe(items);
        var input = WorkItemV1Catalog.Request with { TenantId = new(TenantA), Parent = new("member") };
        page = Story48Streams.Page(TenantA, registry.Aggregate, new ChildRequested("registry", 1, input.TenantId,
            new("registry"), "key", input)) with { Domain = registry.Domain };
        var processes = await catalog.ListAsync(null, 256, token);
        processes.IsIncomplete.ShouldBeFalse();
        processes.Sources.ShouldBe([items[0], registry, items[1]]);
        await checkpoints.EnsureCandidateAsync(registry, token);
        var owned = (await checkpoints.AcquireAsync(registry, token)).ShouldNotBeNull();
        await checkpoints.ReleaseAsync(owned, token);
        page = null;
        reason = StreamReplayReasonCodes.MissingStream;
        (await catalog.ListAsync(null, 256, token)).Sources.ShouldContain(registry);
        (await ((IReminderTargetCatalog)catalog).ListAsync(null, 256, token)).Sources.ShouldBe(items);
        environment.EnvironmentName.Returns(Environments.Production);
        (await catalog.ListAsync(null, 256, token)).Sources.ShouldBe(items);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FirstRegistryDrainsPastMissingParentWithOrWithoutCallback(bool callback)
    {
        var token = TestContext.Current.CancellationToken;
        var store = new InMemoryReadModelStore();
        var options = Options.Create(new EventStoreProcessOptions { RetryLimit = 10 });
        var checkpoints = new ProcessCheckpointStore(store, options, TimeProvider.System);
        var source = new ProcessSource(TenantA, "work-tree", "registry");
        var policy = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { [$"Works:WorkTree:Tenants:{TenantA}:TopologyQuota"] = "1" }).Build();
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(Environments.Development);
        var gateway = Substitute.For<IEventStoreGatewayClient>();
        StreamReadPage? page = null;
        gateway.ReadWorkloadStreamAsync(Arg.Any<StreamReadRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            if (page is null) throw new EventStoreGatewayException(404, "missing", reasonCode: StreamReplayReasonCodes.MissingStream);
            var request = call.Arg<StreamReadRequest>();
            StreamReadEvent[] tail = [.. page.Events.Where(e => e.SequenceNumber > request.FromSequence).Take(request.PageSize)];
            return Task.FromResult(page with { Events = tail, Metadata = page.Metadata with
            { FromSequence = request.FromSequence, EventCount = tail.Length, LastSequenceReturned = tail.LastOrDefault()?.SequenceNumber,
                IsTruncated = tail.Length > 0 && tail[^1].SequenceNumber < page.Metadata.LatestSequence } });
        });
        var catalog = new WorksProcessSourceCatalog(new SharedProjectionEpochCoordinator(store, store),
            configuration: policy, environment: environment, gateway: gateway, checkpoints: checkpoints);
        for (int attempt = 0; attempt <= 10; attempt++)
            (await catalog.ListAsync(null, 256, token)).Sources.ShouldBeEmpty();
        (await checkpoints.GetAsync(source, token)).Fence.ShouldBe(0);
        var input = WorkItemV1Catalog.Request with { TenantId = new(TenantA), SuspendParentUntilChildCompletes = false };
        page = Story48Streams.Page(TenantA, "registry",
            new ChildRequested("registry", 1, input.TenantId, new("registry"), "missing", input with { Parent = new("absent") }),
            new ChildRequested("registry", 2, input.TenantId, new("registry"), "valid", input)) with { Domain = "work-tree" };
        if (callback) await checkpoints.EnsureCandidateAsync(source, token);
        (await catalog.ListAsync(null, 256, token)).Sources.ShouldHaveSingleItem().ShouldBe(source);
        var streams = new WorksSourceStreamReader(gateway, Options.Create(new WorksRecoveryOptions()));
        var authority = Substitute.For<IReminderDelegationTokenProvider>();
        authority.GetDelegationTokenAsync(Arg.Any<ReminderDelegationRequest>(), Arg.Any<CancellationToken>()).Returns("synthetic");
        var delegation = new WorksProcessDelegationProvider(authority, streams, policy, environment);
        var submitter = Substitute.For<ITrustedEffectSubmitter>();
        var outcomes = new List<TrustedEffectDisposition>();
        submitter.SubmitAsync(Arg.Any<TrustedEffectSubmission>(), Arg.Any<TrustedEffectContext>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var effect = call.Arg<TrustedEffectSubmission>();
            var command = JsonSerializer.Deserialize<AdmitChild>(effect.CommandPayload).ShouldNotBeNull();
            var state = new WorkItemState();
            if (effect.Identity.TargetAggregate == input.Parent.Value)
                state.Apply(new WorkItemCreated(input.Parent.Value, 1, input.TenantId, input.Parent, new("parent")));
            var result = WorkItemAggregate.Admit(command, state);
            var disposition = result.IsRejection ? TrustedEffectDisposition.Rejection : TrustedEffectDisposition.Success;
            outcomes.Add(disposition);
            return Task.FromResult(new TrustedEffectResult(EffectIdentityCodec.ComputeEffectId(effect.Identity), disposition, false, null));
        });
        for (int restart = 0; restart < 2; restart++)
        {
            var runner = new CheckpointedProcessRunner(gateway, new WorksProcessTranslator(streams), delegation, submitter,
                new ProcessCheckpointStore(store, options, TimeProvider.System), options);
            var run = await runner.RunAsync(source, token);
            run.Status.ShouldBe(ProcessSourceStatus.Active);
            run.Checkpoint.ShouldBe(2);
            (await checkpoints.GetAsync(source, token)).PendingPlan.ShouldBeNull();
        }
        outcomes.ShouldBe([TrustedEffectDisposition.Rejection, TrustedEffectDisposition.Success]);
    }

    /// <summary>All SDK members remain discoverable, including terminal and expiry-only sources with no date awaits.</summary>
    [Fact]
    public async Task ProcessCatalogUsesRetainedMembershipAndKeysetContinuation()
    {
        var store = new InMemoryReadModelStore();
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await SeedAsync(coordinator, TenantA, "a-terminal",
            new WorkItemCancelled("a-terminal", 2, new TenantId(TenantA), new WorkItemId("a-terminal")));
        await SeedAsync(coordinator, TenantA, "b-expiry-only",
            new WorkItemRescheduled("b-expiry-only", 2, new TenantId(TenantA), new WorkItemId("b-expiry-only"), new WorkItemSchedule()));
        var catalog = new WorksProcessSourceCatalog(coordinator);
        Hexalith.EventStore.Client.Processes.ProcessSourcePage first = await catalog.ListAsync(null, 1, TestContext.Current.CancellationToken);
        first.Sources.ShouldHaveSingleItem().Aggregate.ShouldBe("a-terminal");
        first.NextKey.ShouldNotBeNull();
        var restarted = new WorksProcessSourceCatalog(new SharedProjectionEpochCoordinator(store, store));
        Hexalith.EventStore.Client.Processes.ProcessSourcePage next = await restarted.ListAsync(first.NextKey, 1, TestContext.Current.CancellationToken);
        next.Sources.ShouldHaveSingleItem().Aggregate.ShouldBe("b-expiry-only");
        next.NextKey.ShouldBeNull();
    }

    private const string TenantA = "tenant-sdk-recovery-a";
    private const string TenantB = "tenant-sdk-recovery-b";
    private static readonly DateTimeOffset s_instant = new(2026, 10, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions s_web = new(JsonSerializerDefaults.Web);
    private static readonly IOptions<WorksProjectionOptions> s_sdkOptions =
        Options.Create(new WorksProjectionOptions { UseSdkDelivery = true });



    /// <summary>Offboarding removes discovery membership and reconstructed catalogs never resurrect it.</summary>
    [Fact]
    public async Task ProcessCatalogDoesNotResurrectOffboardedScope()
    {
        var store = new InMemoryReadModelStore();
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await SeedAsync(coordinator, TenantA, "offboarded", Suspended(TenantA, "offboarded"));
        var handler = new WorkItemSharedProjectionRebuildHandler(s_sdkOptions);
        await coordinator.OffboardTenantAsync(handler.CreateScope(TenantA), "synthetic-audit", TestContext.Current.CancellationToken);
        var page = await new WorksProcessSourceCatalog(new SharedProjectionEpochCoordinator(store, store))
            .ListAsync(null, 256, TestContext.Current.CancellationToken);
        page.Sources.ShouldBeEmpty();
        page.IsIncomplete.ShouldBeFalse();
        (await new SharedProjectionEpochCoordinator(store, store).GetStatusAsync(handler.CreateScope(TenantA), TestContext.Current.CancellationToken))
            .IsOffboarded.ShouldBeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DiscoveryExcludesOffboardedRegistryAndBoundsSlowProbe(bool offboarded)
    {
        var token = TestContext.Current.CancellationToken;
        var store = new InMemoryReadModelStore();
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await SeedAsync(coordinator, TenantA, "member", Suspended(TenantA, "member"));
        await SeedAsync(coordinator, TenantB, "healthy", Suspended(TenantB, "healthy"));
        if (offboarded)
            await coordinator.OffboardTenantAsync(new WorkItemSharedProjectionRebuildHandler(s_sdkOptions).CreateScope(TenantA),
                "synthetic-audit", token);
        var policy = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { [$"Works:WorkTree:Tenants:{TenantA}:TopologyQuota"] = "1" }).Build();
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(Environments.Development);
        var gateway = Substitute.For<IEventStoreGatewayClient>();
        var pending = new TaskCompletionSource<StreamReadPage>(TaskCreationOptions.RunContinuationsAsynchronously);
        gateway.ReadWorkloadStreamAsync(Arg.Any<StreamReadRequest>(), Arg.Any<CancellationToken>()).Returns(pending.Task);
        var checkpoints = new ProcessCheckpointStore(store, Options.Create(new EventStoreProcessOptions()), TimeProvider.System);
        var catalog = new WorksProcessSourceCatalog(coordinator, configuration: policy, environment: environment,
            gateway: gateway, checkpoints: checkpoints, options: Options.Create(new WorksRecoveryOptions { ContextReadTimeout = TimeSpan.FromSeconds(3) }));
        try
        {
            var result = await catalog.ListAsync(null, 256, token).WaitAsync(TimeSpan.FromMilliseconds(500), token);
            result.IsIncomplete.ShouldBe(!offboarded);
            result.Sources.ShouldContain(new ProcessSource(TenantB, "work", "healthy"));
            result.Sources.Any(s => s.Domain == "work-tree").ShouldBeFalse();
            if (offboarded) gateway.ReceivedCalls().ShouldBeEmpty();
        }
        finally { pending.TrySetCanceled(token); }
    }

    /// <summary>A tenant-local tombstone outage retains SDK incomplete evidence while a healthy later tenant progresses across restart.</summary>
    [Theory]
    [InlineData("outage")]
    [InlineData("tombstone")]
    [InlineData("epoch")]
    [InlineData("generation")]
    [InlineData("shard")]
    public async Task TombstoneOutageAllowsHealthyMembershipAndDurableRecoveryAcrossRestart(string mode)
    {
        var store = new InMemoryReadModelStore();
        var normal = new SharedProjectionEpochCoordinator(store, store);
        await SeedAsync(normal, TenantA, "unavailable", Suspended(TenantA, "unavailable"));
        await SeedAsync(normal, TenantB, "healthy", Suspended(TenantB, "healthy"));
        var unavailable = new TombstoneUnavailableReadModelStore(store, TenantA);
        var family = new WorkItemSharedProjectionRebuildHandler(s_sdkOptions).CreateScope(TenantA);
        string blockedRead = mode;
        if (mode == "shard")
        {
            CancellationToken ct = TestContext.Current.CancellationToken;
            var served = await WorksRuntimeIndexReader.ReadAsync(normal, family, ct);
            string key = served.Value.ShouldNotBeNull().Documents.Keys
                .Single(key => key.StartsWith(WorksReadModelKeys.RuntimePendingDateKey + ":shards:", StringComparison.Ordinal));
            blockedRead = PhysicalKey(family, served.Generation, key);
        }
        var blocked = new DiscoveryBlockedReadModelStore(store, TenantA, family.ComputeHash(), blockedRead);
        IReadModelStore fault = mode == "outage" ? unavailable : blocked;
        var gateway = Substitute.For<IEventStoreGatewayClient>();
        gateway.ReadWorkloadStreamAsync(Arg.Any<StreamReadRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var request = call.Arg<StreamReadRequest>();
            return Task.FromResult(new StreamReadPage(request.Tenant, request.Domain, request.AggregateId!, [],
                new StreamReadMetadata(0, null, null, 0, 0, false, null)));
        });
        var registrar = Substitute.For<IReminderRegistrar>();
        registrar.ConvergeAsync(Arg.Any<ReminderTarget>(), Arg.Any<CancellationToken>()).Returns(new ReminderConvergenceResult(0, 0, 0, 0, 0));
        ServiceProvider Restart()
        {
            var services = new ServiceCollection().AddLogging();
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
            var environment = Substitute.For<IHostEnvironment>();
            environment.EnvironmentName.Returns(Environments.Development);
            services.AddSingleton(environment);
            services.AddSingleton<IReadModelStore>(fault);
            services.AddSingleton(new SharedProjectionEpochCoordinator(fault, store));
            services.AddSingleton(gateway);
            services.AddSingleton(Substitute.For<IProcessDelegationProvider>());
            services.AddSingleton(Substitute.For<ITrustedEffectSubmitter>());
            services.AddSingleton(registrar);
            services.AddSingleton(Options.Create(new WorksRecoveryOptions()));
            services.AddScoped<WorksSourceStreamReader>();
            services.AddScoped<IReminderTargetCatalog, WorksProcessSourceCatalog>();
            services.AddEventStoreProcesses<WorksProcessSourceCatalog, WorksProcessTranslator>();
            services.AddEventStoreReminders<WorksReminderIntentSource>(options => { options.ActorTypeName = "TombstoneRecoveryActor"; options.Workload = "works"; });
            return services.BuildServiceProvider();
        }
        async Task RemindersAsync(ServiceProvider services)
        {
            object reconciler = services.GetServices<IHostedService>().Single(service => service.GetType().Name == "ReminderReconciler");
            await ((Task)reconciler.GetType().GetMethod("RunPassAsync")!.Invoke(reconciler, [TestContext.Current.CancellationToken])!).ConfigureAwait(false);
        }
        const string catalogKey = "eventstore:reminders:v1:TombstoneRecoveryActor:control:tenants:catalog";
        for (int restart = 0; restart < 2; restart++)
        {
            using ServiceProvider services = Restart();
            var catalog = new WorksProcessSourceCatalog(services.GetRequiredService<SharedProjectionEpochCoordinator>());
            for (int scan = 0; scan < 10; scan++)
            {
                ProcessSourcePage page = await catalog.ListAsync(null, 256, TestContext.Current.CancellationToken);
                page.IsIncomplete.ShouldBeTrue();
                page.Sources.ShouldHaveSingleItem().Tenant.ShouldBe(TenantB);
                // Discovery abandonment must never consume ordinary contextual admission.
                (await new WorksSourceStreamReader(gateway, Options.Create(new WorksRecoveryOptions()))
                    .ReadAsync(TenantB, "healthy", TestContext.Current.CancellationToken)).ShouldBeEmpty();
            }
            if (mode != "outage") blocked.Invocations.ShouldBe(1);
            for (int pass = 0; pass < 4; pass++) await services.GetRequiredService<ProcessReconciler>().RunPassAsync(TestContext.Current.CancellationToken);
            await RemindersAsync(services);
            (await services.GetRequiredService<ProcessCheckpointStore>().ContainsCandidateAsync(new(TenantB, "work", "healthy"), TestContext.Current.CancellationToken)).ShouldBeTrue();
            (await services.GetRequiredService<ProcessSweepStore>().GetAsync(TestContext.Current.CancellationToken)).Unresolved.ShouldBeGreaterThan(0);
            var progress = store.Snapshot<Dictionary<string, JsonElement>>("statestore", catalogKey)!;
            progress["complete"].GetBoolean().ShouldBeFalse();
            progress["isIncomplete"].GetBoolean().ShouldBeTrue();
            var readiness = await services.GetRequiredService<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckService>()
                .CheckHealthAsync(TestContext.Current.CancellationToken);
            readiness.Entries["eventstore-processes-unresolved"].Status.ShouldBe(Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Degraded);
            ((int)readiness.Entries["eventstore-processes-unresolved"].Data["unresolved"]).ShouldBeGreaterThan(0);
            readiness.Entries.Single(entry => entry.Key.Contains("reminders", StringComparison.Ordinal)).Value.Status
                .ShouldBe(Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Degraded);
        }
        unavailable.Unavailable = false;
        blocked.Release();
        // Wait on observable fresh admission, without assuming a provider continuation scheduling delay.
        for (int attempt = 0; ; attempt++)
        {
            if (!(await new WorksProcessSourceCatalog(new SharedProjectionEpochCoordinator(fault, store))
                .ListAsync(null, 256, TestContext.Current.CancellationToken)).IsIncomplete) break;
            attempt.ShouldBeLessThan(500);
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        using (ServiceProvider services = Restart())
        {
            for (int pass = 0; pass < 8; pass++) await services.GetRequiredService<ProcessReconciler>().RunPassAsync(TestContext.Current.CancellationToken);
            await RemindersAsync(services);
            (await services.GetRequiredService<ProcessSweepStore>().GetAsync(TestContext.Current.CancellationToken)).Unresolved.ShouldBe(0);
            store.Snapshot<Dictionary<string, JsonElement>>("statestore", catalogKey)!["complete"].GetBoolean().ShouldBeTrue();
        }
        var handler = new WorkItemSharedProjectionRebuildHandler(s_sdkOptions);
        await normal.OffboardTenantAsync(handler.CreateScope(TenantA), "synthetic-tombstone-audit", TestContext.Current.CancellationToken);
        var retained = await new WorksProcessSourceCatalog(new SharedProjectionEpochCoordinator(fault, store)).ListAsync(null, 256, TestContext.Current.CancellationToken);
        retained.IsIncomplete.ShouldBeFalse();
        retained.Sources.ShouldHaveSingleItem().Tenant.ShouldBe(TenantB);
    }

    /// <summary>A late absent tombstone is discarded; a fresh read must observe an offboard fence before releasing membership.</summary>
    [Fact]
    public async Task LateTombstoneCompletionCannotServeAsFreshOffboardingEvidence()
    {
        var store = new InMemoryReadModelStore();
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await SeedAsync(coordinator, TenantA, "offboarded", Suspended(TenantA, "offboarded"));
        await SeedAsync(coordinator, TenantB, "healthy", Suspended(TenantB, "healthy"));
        var scope = new WorkItemSharedProjectionRebuildHandler(s_sdkOptions).CreateScope(TenantA);
        var blocked = new DiscoveryBlockedReadModelStore(store, TenantA, scope.ComputeHash(), "tombstone");
        var before = await new SharedProjectionEpochCoordinator(blocked, store).GetAvailableControlIndexTenantsAsync(
            WorksReadModelKeys.StateStoreName, WorksReadModelKeys.RuntimeControlIndex, TestContext.Current.CancellationToken);
        before.IsIncomplete.ShouldBeTrue();
        before.Tenants.ShouldBe([TenantB]);
        string Hash(string value) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));
        // Persist the real tombstone shape while retaining registry membership, the crash window before pruning.
        await store.SaveAsync(WorksReadModelKeys.StateStoreName,
            "shared-control-index-tombstone:" + Hash(WorksReadModelKeys.RuntimeControlIndex) + ":" + Hash(TenantA),
            new Dictionary<string, string> { ["indexName"] = WorksReadModelKeys.RuntimeControlIndex, ["tenantId"] = TenantA, ["auditId"] = "synthetic-offboard-fence" },
            TestContext.Current.CancellationToken);
        blocked.Release();
        for (int attempt = 0; ; attempt++)
        {
            var current = await new SharedProjectionEpochCoordinator(blocked, store).GetAvailableControlIndexTenantsAsync(
                WorksReadModelKeys.StateStoreName, WorksReadModelKeys.RuntimeControlIndex, TestContext.Current.CancellationToken);
            current.Tenants.ShouldBe([TenantB]);
            if (!current.IsIncomplete) break;
            attempt.ShouldBeLessThan(500);
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        blocked.Invocations.ShouldBe(1);
    }

    /// <summary>An invalid duplicate family releases no members while a healthy later family remains discoverable.</summary>
    [Fact]
    public async Task DuplicateFamilyMembershipIsRejectedAtomically()
    {
        var store = new InMemoryReadModelStore();
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await SeedAsync(coordinator, TenantA, "invalid", Suspended(TenantA, "invalid"));
        await SeedAsync(coordinator, TenantB, "healthy", Suspended(TenantB, "healthy"));
        var scope = new WorkItemSharedProjectionRebuildHandler(s_sdkOptions).CreateScope(TenantA);
        long generation = (await coordinator.GetStatusAsync(scope, TestContext.Current.CancellationToken)).ActiveGeneration;
        string key = PhysicalKey(scope, generation, WorksReadModelKeys.RuntimeQueueKey);
        await store.SaveAsync(WorksReadModelKeys.StateStoreName,
            PhysicalKey(scope, generation, WorksReadModelKeys.RuntimePendingDateKey),
            WorksRuntimeDocument.From(new PendingDateAwaitTenantIndex()), TestContext.Current.CancellationToken);
        await store.SaveAsync(WorksReadModelKeys.StateStoreName, key, WorksRuntimeDocument.From(new WorksWhatsNextTenantIndex
        { SchemaVersion = WorksReadModelKeys.CurrentSchemaVersion, MemberWorkItemIds = ["invalid", "invalid"] }), TestContext.Current.CancellationToken);
        var page = await new WorksProcessSourceCatalog(new SharedProjectionEpochCoordinator(store, store)).ListAsync(null, 256, TestContext.Current.CancellationToken);
        page.IsIncomplete.ShouldBeTrue();
        page.Sources.ShouldHaveSingleItem().Tenant.ShouldBe(TenantB);
    }

    /// <summary>Retained item or sequence evidence cannot disappear from complete SDK discovery.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MissingFamilyMembershipRetainsIncompleteDiscovery(bool extraItem)
    {
        var store = new InMemoryReadModelStore();
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await SeedAsync(coordinator, TenantA, "retained", Suspended(TenantA, "retained"));
        await SeedAsync(coordinator, TenantB, "healthy", Suspended(TenantB, "healthy"));
        var scope = new WorkItemSharedProjectionRebuildHandler(s_sdkOptions).CreateScope(TenantA);
        long generation = (await coordinator.GetStatusAsync(scope, TestContext.Current.CancellationToken)).ActiveGeneration;
        string key = PhysicalKey(scope, generation, WorksReadModelKeys.RuntimeQueueKey);
        await store.SaveAsync(WorksReadModelKeys.StateStoreName,
            PhysicalKey(scope, generation, WorksReadModelKeys.RuntimePendingDateKey),
            WorksRuntimeDocument.From(new PendingDateAwaitTenantIndex()), TestContext.Current.CancellationToken);
        var missing = new WhatsNextItem(new TenantId(TenantA), new WorkItemId("missing"), WorkItemStatus.Queued,
            null, null, null, null, null, [], [], 1);
        await store.SaveAsync(WorksReadModelKeys.StateStoreName, key, WorksRuntimeDocument.From(new WorksWhatsNextTenantIndex
        {
            SchemaVersion = WorksReadModelKeys.CurrentSchemaVersion,
            Items = extraItem ? new() { ["missing"] = missing } : new(),
            LastSequences = extraItem ? new() { ["retained"] = 1 } : new() { ["retained"] = 1, ["missing"] = 1 },
            MemberWorkItemIds = ["retained"],
        }), TestContext.Current.CancellationToken);

        var page = await new WorksProcessSourceCatalog(new SharedProjectionEpochCoordinator(store, store))
            .ListAsync(null, 256, TestContext.Current.CancellationToken);
        page.IsIncomplete.ShouldBeTrue();
        page.Sources.ShouldHaveSingleItem().Tenant.ShouldBe(TenantB);
    }

    /// <summary>A missing or altered shard invalidates only its own tenant after coordinator reconstruction.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DamagedShardRefusesQueriesAndLeavesHealthyRecoveryMembership(bool altered)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var store = new InMemoryReadModelStore();
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await SeedAsync(coordinator, TenantA, "retained", Suspended(TenantA, "retained"));
        await SeedAsync(coordinator, TenantB, "healthy", Suspended(TenantB, "healthy"));
        var scope = new WorkItemSharedProjectionRebuildHandler(s_sdkOptions).CreateScope(TenantA);
        var served = await WorksRuntimeIndexReader.ReadAsync(coordinator, scope, ct);
        string shard = served.Value.ShouldNotBeNull().Documents.Keys
            .Single(key => key.StartsWith(WorksReadModelKeys.RuntimePendingDateKey + ":shards:", StringComparison.Ordinal));
        string physical = PhysicalKey(scope, served.Generation, shard);
        ReadModelEntry<WorksRuntimeDocument> original = await store.GetAsync<WorksRuntimeDocument>(scope.StoreName, physical, ct);
        if (altered)
        {
            PendingDateAwaitTenantIndex replacement = original.Value.ShouldNotBeNull().As<PendingDateAwaitTenantIndex>();
            replacement.LastSequences["retained"]++;
            await store.SaveAsync(scope.StoreName, physical, WorksRuntimeDocument.From(replacement), ct);
        }
        else
        {
            (await store.TryEraseAsync(scope.StoreName, physical, original.ETag!, ct)).ShouldBeTrue();
        }

        var restarted = new SharedProjectionEpochCoordinator(store, store);
        var catalog = new WorksProcessSourceCatalog(restarted);
        ProcessSourcePage page = await catalog.ListAsync(null, 256, ct);
        page.IsIncomplete.ShouldBeTrue();
        page.Sources.ShouldHaveSingleItem().Tenant.ShouldBe(TenantB);
        var policy = new WorksQueryPolicy(Substitute.For<IPartiesIdentityClient>(),
            Options.Create(new WorksQueryOptions { PermittedCoordinatorWorkloads = ["scheduler"] }));
        var query = new QueryEnvelope(TenantA, "work", "retained", WhatsNextQueryHandler.WhatsNextQueryType,
            [], "correlation", "scheduler", null, false, null, null, "scheduler", false, null, null);
        (await new WhatsNextQueryHandler(policy, restarted).ExecuteAsync(query, ct))
            .ErrorMessage.ShouldBe("projection-unavailable");
        (await new GetWorkItemQueryHandler(policy, restarted).ExecuteAsync(
            query with { QueryType = GetWorkItemQueryHandler.GetWorkItemQueryType }, ct))
            .ErrorMessage.ShouldBe("projection-unavailable");
        (await new WhatsNextQueryHandler(policy, restarted).ExecuteAsync(query with { TenantId = TenantB }, ct))
            .Success.ShouldBeTrue();

        await store.SaveAsync(scope.StoreName, physical, original.Value.ShouldNotBeNull(), ct);
        ProcessSourcePage repaired = await catalog.ListAsync(null, 256, ct);
        repaired.IsIncomplete.ShouldBeFalse();
        repaired.Sources.Select(source => source.Tenant).ShouldBe([TenantA, TenantB]);
    }

    /// <summary>An empty date inventory cannot stand in for the initialized queue inventory.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptyPendingRootCannotReplaceAnInitializedQueue(bool relabelAsQueue)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var store = new InMemoryReadModelStore();
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        const string owner = "populated-queue";
        await SeedAsync(coordinator, TenantA, owner,
            new WorkItemQueued(owner, 2, new TenantId(TenantA), new WorkItemId(owner)));
        await SeedAsync(coordinator, TenantB, "healthy", Suspended(TenantB, "healthy"));
        var scope = new WorkItemSharedProjectionRebuildHandler(s_sdkOptions).CreateScope(TenantA);
        var served = await WorksRuntimeIndexReader.ReadAsync(coordinator, scope, ct);
        WorksRuntimeIndexView view = served.Value.ShouldNotBeNull();
        view.Indexes.Queue.Items.Keys.ShouldBe([owner]);
        WorksRuntimeDocument emptyPending = view.Documents[WorksReadModelKeys.RuntimePendingDateKey].ShouldNotBeNull();
        WorksRuntimeIndexManifest dateInventory = emptyPending.As<WorksRuntimeIndexManifest>();
        dateInventory.MemberCount.ShouldBe(0);
        var replacement = relabelAsQueue
            ? WorksRuntimeDocument.From(dateInventory with { RootKey = WorksReadModelKeys.RuntimeQueueKey })
            : emptyPending;
        string queueKey = PhysicalKey(scope, served.Generation, WorksReadModelKeys.RuntimeQueueKey);
        await store.SaveAsync(scope.StoreName, queueKey, replacement, ct);

        var restarted = new SharedProjectionEpochCoordinator(store, store);
        var catalog = new WorksProcessSourceCatalog(restarted);
        ProcessSourcePage page = await catalog.ListAsync(null, 256, ct);
        page.IsIncomplete.ShouldBeTrue();
        page.Sources.ShouldHaveSingleItem().Tenant.ShouldBe(TenantB);
        var policy = new WorksQueryPolicy(Substitute.For<IPartiesIdentityClient>(),
            Options.Create(new WorksQueryOptions { PermittedCoordinatorWorkloads = ["scheduler"] }));
        var query = new QueryEnvelope(TenantA, "work", owner, WhatsNextQueryHandler.WhatsNextQueryType,
            [], "correlation", "scheduler", null, false, null, null, "scheduler", false, null, null);
        (await new WhatsNextQueryHandler(policy, restarted).ExecuteAsync(query, ct)).ErrorMessage.ShouldBe("projection-unavailable");
        (await new GetWorkItemQueryHandler(policy, restarted).ExecuteAsync(
            query with { QueryType = GetWorkItemQueryHandler.GetWorkItemQueryType }, ct))
            .ErrorMessage.ShouldBe("projection-unavailable");

        await store.SaveAsync(scope.StoreName, queueKey, view.Documents[WorksReadModelKeys.RuntimeQueueKey].ShouldNotBeNull(), ct);
        ProcessSourcePage repaired = await catalog.ListAsync(null, 256, ct);
        repaired.IsIncomplete.ShouldBeFalse();
        repaired.Sources.Select(source => source.Tenant).ShouldBe([TenantA, TenantB]);
    }

    /// <summary>An admitted discovery scan must revalidate roots after a same-generation ordinary write.</summary>
    [Fact]
    public async Task DiscoveryOverlappingOrdinaryDeliveryKeepsHealthyTenantAndRetriesChangedInventory()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var store = new InMemoryReadModelStore();
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await SeedAsync(coordinator, TenantA, "retained", Suspended(TenantA, "retained"));
        await SeedAsync(coordinator, TenantB, "healthy", Suspended(TenantB, "healthy"));
        var scope = new WorkItemSharedProjectionRebuildHandler(s_sdkOptions).CreateScope(TenantA);
        var before = await WorksRuntimeIndexReader.ReadAsync(coordinator, scope, ct);
        string shard = before.Value.ShouldNotBeNull().Documents.Keys
            .Single(key => key.StartsWith(WorksReadModelKeys.RuntimeQueueKey + ":shards:", StringComparison.Ordinal));
        var blocked = new DiscoveryBlockedReadModelStore(store, TenantA, scope.ComputeHash(), PhysicalKey(scope, before.Generation, shard));
        var logger = new Story48RecordingLogger<WorksProcessSourceCatalog>();
        var catalog = new WorksProcessSourceCatalog(new SharedProjectionEpochCoordinator(blocked, store), logger);
        Task<ProcessSourcePage> reading = catalog.ListAsync(null, 256, ct);
        const string added = "new-after-discovery-start";
        try
        {
            await blocked.Started.WaitAsync(TimeSpan.FromSeconds(10), ct);
            await SeedAsync(coordinator, TenantA, added, new WorkItemQueued(added, 2, new TenantId(TenantA), new WorkItemId(added)));
        }
        finally
        {
            blocked.Release();
        }

        ProcessSourcePage observed = await reading.ConfigureAwait(true);
        observed.IsIncomplete.ShouldBeTrue();
        observed.Sources.ShouldHaveSingleItem().Tenant.ShouldBe(TenantB);
        logger.Entries.ShouldHaveSingleItem().Properties["FailureCategory"].ShouldBe("projection-unavailable");
        var current = await WorksRuntimeIndexReader.ReadAsync(coordinator, scope, ct);
        current.Generation.ShouldBe(before.Generation);
        current.Value.ShouldNotBeNull().Documents[shard].ShouldNotBeNull().Value.GetRawText()
            .ShouldBe(before.Value.Documents[shard].ShouldNotBeNull().Value.GetRawText());

        ProcessSourcePage retried = await catalog.ListAsync(null, 256, ct);
        retried.IsIncomplete.ShouldBeFalse();
        retried.Sources.Select(source => source.Tenant).ShouldBe([TenantA, TenantA, TenantB]);
        retried.Sources.Where(source => source.Tenant == TenantA).Select(source => source.Aggregate)
            .Order(StringComparer.Ordinal).ShouldBe([added, "retained"]);
    }

    /// <summary>Invalid documents and store outages remain retryable, preserve healthy tenants, and emit safe diagnostics.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscoveryDiagnosticsPreserveIncompleteRetryAndHealthyTenants(bool corruptDocument)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var store = new InMemoryReadModelStore();
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await SeedAsync(coordinator, TenantA, "retained", Suspended(TenantA, "retained"));
        await SeedAsync(coordinator, TenantB, "healthy", Suspended(TenantB, "healthy"));
        var scope = new WorkItemSharedProjectionRebuildHandler(s_sdkOptions).CreateScope(TenantA);
        long generation = (await coordinator.GetStatusAsync(scope, ct)).ActiveGeneration;
        string key = PhysicalKey(scope, generation, WorksReadModelKeys.RuntimeQueueKey);
        WorksRuntimeDocument original = (await coordinator.ReadGenerationAsync<WorksRuntimeDocument>(
            scope, generation, WorksReadModelKeys.RuntimeQueueKey, ct)).Value!;
        const string secret = "private-tenant-membership-secret";
        if (corruptDocument)
            await store.SaveAsync(WorksReadModelKeys.StateStoreName, key,
                new WorksRuntimeDocument(original.Kind, JsonSerializer.SerializeToElement(secret)), ct);
        var fault = new TombstoneUnavailableReadModelStore(store, TenantA) { Unavailable = !corruptDocument };
        var logger = new Story48RecordingLogger<WorksProcessSourceCatalog>();
        var catalog = new WorksProcessSourceCatalog(new SharedProjectionEpochCoordinator(fault, store), logger);

        var page = await catalog.ListAsync(null, 256, ct);

        page.IsIncomplete.ShouldBeTrue();
        page.Sources.ShouldHaveSingleItem().Tenant.ShouldBe(TenantB);
        logger.Entries.ShouldNotBeEmpty();
        foreach (var entry in logger.Entries)
        {
            entry.EventId.Id.ShouldBe(4511);
            entry.Level.ShouldBe(Microsoft.Extensions.Logging.LogLevel.Warning);
            entry.Exception.ShouldBeNull();
            entry.Message.ShouldNotContain(secret);
            entry.Message.ShouldNotContain("synthetic tenant-local tombstone outage");
        }
        if (corruptDocument)
        {
            var entry = logger.Entries.ShouldHaveSingleItem();
            entry.Properties["TenantId"].ShouldBe(TenantA);
            entry.Properties["FailureCategory"].ShouldBe("invalid-document");
        }
        else logger.Entries.ShouldContain(entry => Equals(entry.Properties["FailureCategory"], "control-index-unavailable"));

        var throwing = new WorksProcessSourceCatalog(new SharedProjectionEpochCoordinator(fault, store),
            new ThrowingDiagnosticLogger<WorksProcessSourceCatalog>());
        var despiteLoggerFailure = await throwing.ListAsync(null, 256, ct);
        despiteLoggerFailure.IsIncomplete.ShouldBeTrue();
        despiteLoggerFailure.Sources.ShouldHaveSingleItem().Tenant.ShouldBe(TenantB);

        await store.SaveAsync(WorksReadModelKeys.StateStoreName, key, original, ct);
        fault.Unavailable = false;
        int failures = logger.Entries.Count;
        var repaired = await catalog.ListAsync(null, 256, ct);
        repaired.IsIncomplete.ShouldBeFalse();
        repaired.Sources.Select(source => source.Tenant).Order(StringComparer.Ordinal).ShouldBe([TenantA, TenantB]);
        logger.Entries.Count.ShouldBe(failures);
        (await store.GetAsync<WorksRuntimeDocument>(WorksReadModelKeys.StateStoreName, key, ct)).Value!.Value.GetRawText()
            .ShouldBe(original.Value.GetRawText());
    }

    /// <summary>A global index outage keeps the SDK failure contract and reports content-free scope diagnostics.</summary>
    [Fact]
    public async Task GlobalDiscoveryFailureIsDiagnosedWithoutChangingCancellationOrFailure()
    {
        var store = new DiagnosticUnavailableReadModelStore(new IOException("private-global-registry-secret"));
        var logger = new Story48RecordingLogger<WorksProcessSourceCatalog>();
        var coordinator = new SharedProjectionEpochCoordinator(store, new InMemoryReadModelStore());
        var catalog = new WorksProcessSourceCatalog(coordinator, logger);
        await Should.ThrowAsync<IOException>(() => catalog.ListAsync(null, 256, TestContext.Current.CancellationToken));
        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Properties["TenantId"].ShouldBe(string.Empty);
        entry.Properties["FailureCategory"].ShouldBe("control-index-dependency-unavailable");
        entry.Exception.ShouldBeNull();
        entry.Message.ShouldNotContain("private-global-registry-secret");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Should.ThrowAsync<OperationCanceledException>(() => catalog.ListAsync(null, 256, cancelled.Token));
        logger.Entries.Count.ShouldBe(1);
        var throwing = new WorksProcessSourceCatalog(coordinator, new ThrowingDiagnosticLogger<WorksProcessSourceCatalog>());
        await Should.ThrowAsync<IOException>(() => throwing.ListAsync(null, 256, TestContext.Current.CancellationToken));
    }

    private static async Task DegradeAsync(SharedProjectionEpochCoordinator coordinator, string source, bool parking)
    {
        var handler = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions
        { UseSdkDelivery = true, MaxUndecodableEventDispatchesBeforeParking = 1 }));
        var scope = handler.CreateScope(TenantA);
        var lease = await coordinator.RefreshLeaseAsync(scope, handler.OrdinaryWriterId, TestContext.Current.CancellationToken).ConfigureAwait(false);
        var delivery = new SharedProjectionDelivery(parking ? "first-parked-source" : source, parking ? 1 : 2,
            [0xff], [], new SharedProjectionControlIndexIntent(WorksReadModelKeys.RuntimeControlIndex));
        var result = await coordinator.JournalAsync(scope, lease, delivery, TestContext.Current.CancellationToken).ConfigureAwait(false);
        if (parking)
        {
            result.ShouldBe(SharedProjectionJournalResult.Journaled);
            _ = await coordinator.CatchUpAsync(scope, (item, generation, token) => handler.FoldCatchUpAsync(item, generation, coordinator, token),
                TestContext.Current.CancellationToken).ConfigureAwait(false);
            (await coordinator.GetStatusAsync(scope, TestContext.Current.CancellationToken).ConfigureAwait(false)).ParkingEvidence.ShouldHaveSingleItem();
        }
        else result.ShouldBe(SharedProjectionJournalResult.IdentityConflict);
    }



    private static async Task SeedAsync(SharedProjectionEpochCoordinator coordinator, string tenantId,
        string workItemId, IEventPayload secondEvent)
    {
        var handler = new WorkItemSharedProjectionRebuildHandler(s_sdkOptions);
        SharedProjectionScope scope = handler.CreateScope(tenantId);
        SharedProjectionLease lease = await coordinator.RegisterWriterAsync(scope, handler.OrdinaryWriterId,
            TestContext.Current.CancellationToken).ConfigureAwait(false);
        IEventPayload[] events = [Created(tenantId, workItemId), secondEvent];
        for (int index = 0; index < events.Length; index++)
        {
            long sequence = index + 1;
            var dto = new ProjectionEventDto(events[index].GetType().Name,
                JsonSerializer.SerializeToUtf8Bytes(events[index], events[index].GetType()),
                "json", sequence, DateTimeOffset.UnixEpoch, "corr-sdk-recovery", GlobalPosition: sequence);
            var delivery = new SharedProjectionDelivery(workItemId, sequence,
                JsonSerializer.SerializeToUtf8Bytes(new ProjectionRequest(tenantId, "work", workItemId, [dto]), s_web),
                JsonSerializer.SerializeToUtf8Bytes(sequence),
                new SharedProjectionControlIndexIntent(WorksReadModelKeys.RuntimeControlIndex));
            (await coordinator.JournalAsync(scope, lease, delivery, TestContext.Current.CancellationToken)
                .ConfigureAwait(false))
                .ShouldBe(SharedProjectionJournalResult.Journaled);
            _ = await coordinator.CatchUpAsync(scope,
                (item, generation, token) => handler.FoldCatchUpAsync(item, generation, coordinator, token),
                TestContext.Current.CancellationToken).ConfigureAwait(false);
            lease = await coordinator.RefreshLeaseAsync(scope, handler.OrdinaryWriterId,
                TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    private static string PhysicalKey(SharedProjectionScope scope, long generation, string logicalKey)
        => FormattableString.Invariant($"shared-generation:{scope.ComputeHash()}:{generation}:")
            + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(logicalKey)));

    private static WorkItemCreated Created(string tenantId, string workItemId)
        => new(workItemId, 1, new TenantId(tenantId), new WorkItemId(workItemId), new Obligation("Recovery proof"));

    private static WorkItemSuspended Suspended(string tenantId, string workItemId)
        => new(workItemId, 2, new TenantId(tenantId), new WorkItemId(workItemId),
            [AwaitCondition.DateReached(s_instant)]);
}
