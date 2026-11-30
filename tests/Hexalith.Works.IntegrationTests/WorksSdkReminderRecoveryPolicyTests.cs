using System.Reflection;
using System.Text.Json;

using Dapr.Actors;
using Dapr.Actors.Client;
using Dapr.Actors.Runtime;

using Hexalith.EventStore.Client.Discovery;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Client.Reminders;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Reminders;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.Testing.Fakes;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Projections;
using Hexalith.Works.Projections.SharedRebuild;
using Hexalith.Works.Runtime;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using NSubstitute;
using Shouldly;

namespace Hexalith.Works.IntegrationTests;

/// <summary>Qualifies the SDK replacement for legacy startup-only reminder recovery and its operator evidence.</summary>
[Collection("SDK discovery admission")]
public sealed class WorksSdkReminderRecoveryPolicyTests
{
    private const string Tenant = "tenant-reminder-policy";
    private const string ActorType = "WorksSdkReminderActor";
    private const string Prefix = "eventstore:reminders:v1:" + ActorType;
    private static readonly DateTimeOffset s_now = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Actual SDK convergence refuses an initial suspension before any durable reminder state or scheduler operation.</summary>
    [Fact]
    public async Task SuspensionWithoutCreationCannotPersistOrScheduleAReminder()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string item = "corrupt-initial-suspension";
        var store = new InMemoryReadModelStore();
        var page = Story48Streams.Page(Tenant, item, new WorkItemSuspended(item, 1,
            new TenantId(Tenant), new WorkItemId(item), [AwaitCondition.DateReached(s_now.AddDays(1))]));
        var scheduler = (WorksReminderSchedulerProxy)DispatchProxy.Create(SdkType("IReminderScheduler"), typeof(WorksReminderSchedulerProxy));
        using ServiceProvider services = Services(store, Substitute.For<IReminderRegistrar>(), new(), page);
        using IServiceScope scope = services.CreateScope();
        string actorId = ReminderIdentityCodec.ComputeActorId(Tenant, item);
        var exception = await Should.ThrowAsync<InvalidOperationException>(() => InvokeAsync(
            scope.ServiceProvider.GetRequiredService(SdkType("ReminderCoordinator")), "ConvergeAsync",
            actorId, new ReminderTarget(Tenant, "work", item), scheduler, ct));
        exception.Message.ShouldContain("before creation");
        store.SnapshotRaw("statestore", Prefix + ":item:" + actorId).ShouldBeNull();
        store.SnapshotRaw("statestore", Prefix + ":tenant:" + Tenant + ":candidates").ShouldBeNull();
        store.SnapshotRaw("statestore", Prefix + ":control:tenants").ShouldBeNull();
        scheduler.Arms.ShouldBeEmpty();
        scheduler.Held.ShouldBeEmpty();
    }

    /// <summary>Six failed passes do not exhaust recovery; the same hosted worker recovers without a restart.</summary>
    [Fact]
    public async Task PeriodicRecoveryContinuesPastLegacyAttemptBudgetAndRecoversReadiness()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var store = new InMemoryReadModelStore();
        var logs = new WorksReminderRecoveryLogCapture();
        // Stop at the completed-pass boundary before another BeginPass can mark readiness pending.
        logs.Recorded = (id, properties) =>
        {
            if (id == 200210 && (int)properties["Armed"]! == 1 && (int)properties["Incomplete"]! == 0)
                lifetime.Cancel();
        };
        IReminderRegistrar registrar = Substitute.For<IReminderRegistrar>();
        int repaired = 0;
        registrar.ConvergeAsync(Arg.Any<ReminderTarget>(), Arg.Any<CancellationToken>()).Returns(_ =>
            Volatile.Read(ref repaired) == 0
                ? Task.FromException<ReminderConvergenceResult>(new IOException("private-dependency-secret"))
                : Task.FromResult(new ReminderConvergenceResult(1, 0, 0, 0, 0)));
        using ServiceProvider services = Services(store, registrar, logs);
        await IndexAsync(services, new(Tenant, "work", "retry-item"), ct);
        var worker = (BackgroundService)services.GetRequiredService(SdkType("ReminderReconciler"));
        services.GetServices<IHostedService>().ShouldContain(worker);
        await worker.StartAsync(lifetime.Token);
        try
        {
            await WaitAsync(() => logs.Entries.Count(entry => entry.EventId == 200210) >= 6, ct);
            (await HealthAsync(services, ct)).Status.ShouldBe(HealthStatus.Degraded);
            Discovery(store, "indexed").GetProperty("isIncomplete").GetBoolean().ShouldBeTrue();
            logs.Entries.Count(entry => entry.EventId == 200211).ShouldBeGreaterThanOrEqualTo(6);
            Volatile.Write(ref repaired, 1);
            await WaitAsync(() => logs.Entries.Any(entry => entry.EventId == 200210
                && (int)entry.Properties["Armed"]! == 1 && (int)entry.Properties["Incomplete"]! == 0), ct);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
        (await HealthAsync(services, ct)).Status.ShouldBe(HealthStatus.Healthy);
        Discovery(store, "indexed").GetProperty("complete").GetBoolean().ShouldBeTrue();
        AssertSafeDiagnostics(logs);
    }

    /// <summary>Provider cancellation and ordinary outages preserve healthy counts, durable incompleteness and later service.</summary>
    /// <param name="foreignCancellation">Whether the failed dependency throws cancellation without cancelling the caller.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedCandidateRetainsEarlierAndLaterEvidenceAcrossReconstruction(bool foreignCancellation)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var store = new InMemoryReadModelStore();
        var logs = new WorksReminderRecoveryLogCapture();
        ReminderTarget[] targets = [.. new[] { "first", "middle", "last" }.Select(item => new ReminderTarget(Tenant, "work", item))
            .OrderBy(target => ReminderIdentityCodec.ComputeActorId(target.Tenant, target.Aggregate), StringComparer.Ordinal)];
        var attempted = new List<ReminderTarget>();
        using var foreign = new CancellationTokenSource();
        foreign.Cancel();
        IReminderRegistrar registrar = Substitute.For<IReminderRegistrar>();
        registrar.ConvergeAsync(Arg.Any<ReminderTarget>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            ReminderTarget target = call.Arg<ReminderTarget>();
            attempted.Add(target);
            return target == targets[1]
                ? Task.FromException<ReminderConvergenceResult>(foreignCancellation
                    ? new OperationCanceledException("private-dependency-secret", foreign.Token)
                    : new IOException("private-dependency-secret"))
                : Task.FromResult(new ReminderConvergenceResult(1, 1, 0, 0, 0));
        });
        byte[] originalTenantIndex;
        const string unavailableTenant = "aaa-unavailable-tenant";
        string unavailableKey = Prefix + ":tenant:" + unavailableTenant + ":candidates";
        using (ServiceProvider services = Services(store, registrar, logs))
        {
            await IndexAsync(services, new(unavailableTenant, "work", "unreadable-index"), ct);
            originalTenantIndex = store.SnapshotRaw("statestore", unavailableKey).ShouldNotBeNull();
            // An earlier tenant is unreadable before the middle healthy-tenant candidate fails.
            await store.SaveAsync("statestore", unavailableKey,
                new Dictionary<string, object?> { ["tenant"] = unavailableTenant, ["candidates"] = null }, ct);
            foreach (ReminderTarget target in targets) await IndexAsync(services, target, ct);
            object pass = await RunPassAsync(services, ct);
            Property<int>(pass, "Tenants").ShouldBe(2);
            Property<int>(pass, "Candidates").ShouldBe(3);
            Property<int>(pass, "Armed").ShouldBe(2);
            Property<int>(pass, "Submitted").ShouldBe(2);
            Property<int>(pass, "Incomplete").ShouldBe(2);
            attempted.ShouldBe(targets);
            ct.IsCancellationRequested.ShouldBeFalse();
            (await HealthAsync(services, ct)).Status.ShouldBe(HealthStatus.Degraded);
        }
        JsonElement failed = Discovery(store, "indexed");
        failed.GetProperty("isIncomplete").GetBoolean().ShouldBeTrue();
        failed.GetProperty("complete").GetBoolean().ShouldBeFalse();
        var warning = logs.Entries.Single(entry => entry.EventId == 200211);
        warning.Properties["ActorId"].ShouldBe(ReminderIdentityCodec.ComputeActorId(Tenant, targets[1].Aggregate));
        warning.Properties["ExceptionType"].ShouldBe(foreignCancellation ? "OperationCanceledException" : "IOException");
        var completed = logs.Entries.Single(entry => entry.EventId == 200210);
        var scanFailure = logs.Entries.Single(entry => entry.EventId == 200212);
        scanFailure.Properties["Scope"].ShouldBe("tenant-candidates");
        completed.Properties["Armed"].ShouldBe(2);
        completed.Properties["Submitted"].ShouldBe(2);
        completed.Properties["Incomplete"].ShouldBe(2);
        AssertSafeDiagnostics(logs);
        // Restore the exact valid tenant index; reconstruct over the original retained candidates.
        using (JsonDocument restored = JsonDocument.Parse(originalTenantIndex))
            await store.SaveAsync("statestore", unavailableKey, restored, ct);

        IReminderRegistrar healthy = Substitute.For<IReminderRegistrar>();
        healthy.ConvergeAsync(Arg.Any<ReminderTarget>(), Arg.Any<CancellationToken>())
            .Returns(new ReminderConvergenceResult(1, 0, 0, 0, 0));
        using ServiceProvider restarted = Services(store, healthy, new());
        (await HealthAsync(restarted, ct)).Status.ShouldBe(HealthStatus.Degraded);
        object recovered = await RunPassAsync(restarted, ct);
        Property<int>(recovered, "Candidates").ShouldBe(4);
        Property<int>(recovered, "Incomplete").ShouldBe(0);
        Discovery(store, "indexed").GetProperty("isIncomplete").GetBoolean().ShouldBeFalse();
        (await HealthAsync(restarted, ct)).Status.ShouldBe(HealthStatus.Healthy);
        using JsonDocument candidates = JsonDocument.Parse(store.SnapshotRaw("statestore", Prefix + ":tenant:" + Tenant + ":candidates").ShouldNotBeNull());
        candidates.RootElement.GetProperty("candidates").GetArrayLength().ShouldBe(3);
    }

    /// <summary>A stalled actor proxy cannot stop later reminders; a later pass retries its retained target.</summary>
    [Fact]
    public async Task StalledActorRegistrationPreservesRecoveryProgress()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var store = new InMemoryReadModelStore();
        var logs = new WorksReminderRecoveryLogCapture();
        ReminderTarget[] targets = [.. new[] { "hung-actor", "healthy-actor" }
            .Select(item => new ReminderTarget(Tenant, "work", item))
            .OrderBy(target => ReminderIdentityCodec.ComputeActorId(Tenant, target.Aggregate), StringComparer.Ordinal)];
        string stalledId = ReminderIdentityCodec.ComputeActorId(Tenant, targets[0].Aggregate);
        string healthyId = ReminderIdentityCodec.ComputeActorId(Tenant, targets[1].Aggregate);
        var stalledCall = new TaskCompletionSource<ReminderConvergenceResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        IReminderActor stalled = Substitute.For<IReminderActor>();
        stalled.ConvergeAsync(targets[0]).Returns(stalledCall.Task);
        IReminderActor healthy = Substitute.For<IReminderActor>();
        healthy.ConvergeAsync(targets[1]).Returns(new ReminderConvergenceResult(1, 0, 0, 0, 0));
        IActorProxyFactory proxies = Substitute.For<IActorProxyFactory>();
        proxies.CreateActorProxy<IReminderActor>(Arg.Is<ActorId>(id => id.GetId() == stalledId), ActorType).Returns(stalled);
        proxies.CreateActorProxy<IReminderActor>(Arg.Is<ActorId>(id => id.GetId() == healthyId), ActorType).Returns(healthy);
        using ServiceProvider services = Services(store, null, logs, actorProxyFactory: proxies);
        foreach (ReminderTarget target in targets) await IndexAsync(services, target, ct);

        var converged = new ReminderConvergenceResult(1, 0, 0, 0, 0);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        Task<object> passTask = RunPassAsync(services, deadline.Token);
        try
        {
            object pass = await passTask.WaitAsync(deadline.Token);
            Property<int>(pass, "Armed").ShouldBe(1);
            Property<int>(pass, "Incomplete").ShouldBe(1);
            stalledCall.Task.IsCompleted.ShouldBeFalse();
            _ = stalled.Received(1).ConvergeAsync(targets[0]);
            _ = healthy.Received(1).ConvergeAsync(targets[1]);
            (await HealthAsync(services, ct)).Status.ShouldBe(HealthStatus.Degraded);
            Discovery(store, "indexed").GetProperty("isIncomplete").GetBoolean().ShouldBeTrue();
            logs.Entries.Single(entry => entry.EventId == 200211).Properties["ActorId"].ShouldBe(stalledId);
        }
        finally
        {
            stalledCall.TrySetResult(converged);
            try { await passTask.ConfigureAwait(true); }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested) { }
        }

        IReminderActor recovered = Substitute.For<IReminderActor>();
        recovered.ConvergeAsync(targets[0]).Returns(converged);
        proxies.CreateActorProxy<IReminderActor>(Arg.Is<ActorId>(id => id.GetId() == stalledId), ActorType).Returns(recovered);
        var retryLogs = new WorksReminderRecoveryLogCapture();
        using ServiceProvider restarted = Services(store, null, retryLogs, actorProxyFactory: proxies);
        object retry;
        while (true)
        {
            int previousWarnings = retryLogs.Entries.Count(entry => entry.EventId == 200211);
            retry = await RunPassAsync(restarted, deadline.Token);
            var warning = retryLogs.Entries.Where(entry => entry.EventId == 200211).Skip(previousWarnings).SingleOrDefault();
            if (warning.Properties is null || (string?)warning.Properties["ExceptionType"] != "ProcessReadAdmissionException")
                break;

            // The completed remoting task can still be releasing its SDK admission slot.
            warning.Properties["ActorId"].ShouldBe(stalledId);
            await Task.Delay(20, deadline.Token);
        }
        Property<int>(retry, "Armed").ShouldBe(2);
        Property<int>(retry, "Incomplete").ShouldBe(0);
        _ = recovered.Received(1).ConvergeAsync(targets[0]);
        Discovery(store, "indexed").GetProperty("isIncomplete").GetBoolean().ShouldBeFalse();
        (await HealthAsync(restarted, ct)).Status.ShouldBe(HealthStatus.Healthy);
    }

    /// <summary>The caller can time out while the live SDK actor turn is still waiting for its item store.</summary>
    [Fact]
    public async Task ReminderActorTurnKeepsWaitingAfterCallerDeadline()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string item = "stalled-item-state";
        string actorId = ReminderIdentityCodec.ComputeActorId(Tenant, item);
        string key = Prefix + ":item:" + actorId;
        var store = new InMemoryReadModelStore();
        var delayed = new WorksDelayedReminderItemRead(store, key);
        var page = Story48Streams.Page(Tenant, item, new WorkItemCreated(item, 1,
            new TenantId(Tenant), new WorkItemId(item), new Obligation("no date intent")));
        using ServiceProvider services = Services(store, null, new(), page, readModelStore: delayed);
        using IServiceScope scope = services.CreateScope();
        var host = ActorHost.CreateForTest<ReminderActor>(new ActorTestOptions { ActorId = new ActorId(actorId) });
        var actor = new ReminderActor(host, scope.ServiceProvider);
        Task<ReminderConvergenceResult> turn = actor.ConvergeAsync(new ReminderTarget(Tenant, "work", item));
        ReminderConvergenceResult result;
        try
        {
            CancellationToken providerCancellation = await delayed.Entered.WaitAsync(TimeSpan.FromSeconds(5), ct);
            providerCancellation.CanBeCanceled.ShouldBeFalse();
            await Should.ThrowAsync<TimeoutException>(() => turn.WaitAsync(TimeSpan.FromMilliseconds(500), ct));
            turn.IsCompleted.ShouldBeFalse();
            store.SnapshotRaw("statestore", key).ShouldBeNull();
        }
        finally
        {
            delayed.Release();
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            result = await turn.WaitAsync(cleanup.Token).ConfigureAwait(true);
        }

        result.Armed.ShouldBe(0);
        result.Unresolved.ShouldBe(0);
        store.SnapshotRaw("statestore", key).ShouldBeNull();
    }

    /// <summary>Host shutdown can interrupt a pass despite a different provider token, without publishing success or losing the durable cursor.</summary>
    [Fact]
    public async Task HostCancellationKeepsIncompletePassAndResumesRetainedCursorAfterRestart()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var store = new InMemoryReadModelStore();
        var logs = new WorksReminderRecoveryLogCapture();
        ReminderTarget[] targets = [.. new[] { "shutdown-a", "shutdown-b", "shutdown-c" }.Select(item => new ReminderTarget(Tenant, "work", item))
            .OrderBy(target => ReminderIdentityCodec.ComputeActorId(target.Tenant, target.Aggregate), StringComparer.Ordinal)];
        IReminderRegistrar registrar = Substitute.For<IReminderRegistrar>();
        var attempted = new List<ReminderTarget>();
        registrar.ConvergeAsync(Arg.Any<ReminderTarget>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            ReminderTarget target = call.Arg<ReminderTarget>();
            attempted.Add(target);
            if (target != targets[1]) return Task.FromResult(new ReminderConvergenceResult(1, 0, 0, 0, 0));
            caller.Cancel();
            return Task.FromException<ReminderConvergenceResult>(new OperationCanceledException("private-dependency-secret", CancellationToken.None));
        });
        using (ServiceProvider services = Services(store, registrar, logs))
        {
            foreach (ReminderTarget target in targets) await IndexAsync(services, target, ct);
            await Should.ThrowAsync<OperationCanceledException>(() => RunPassAsync(services, caller.Token));
            attempted.ShouldBe(targets[..2]);
            HealthCheckResult health = await HealthAsync(services, ct);
            health.Status.ShouldBe(HealthStatus.Degraded);
            health.Data["passPending"].ShouldBe(true);
            logs.Entries.ShouldNotContain(entry => entry.EventId == 200210 || entry.EventId == 200211);
        }
        JsonElement retained = Discovery(store, "indexed");
        retained.GetProperty("complete").GetBoolean().ShouldBeFalse();
        retained.GetProperty("afterKey").GetString().ShouldBe(Tenant + "\0" + ReminderIdentityCodec.ComputeActorId(Tenant, targets[0].Aggregate));
        IReminderRegistrar healthy = Substitute.For<IReminderRegistrar>();
        healthy.ConvergeAsync(Arg.Any<ReminderTarget>(), Arg.Any<CancellationToken>())
            .Returns(new ReminderConvergenceResult(1, 0, 0, 0, 0));
        using ServiceProvider restarted = Services(store, healthy, new());
        Property<int>(await RunPassAsync(restarted, ct), "Candidates").ShouldBe(2);
        _ = await healthy.DidNotReceive().ConvergeAsync(targets[0], Arg.Any<CancellationToken>());
        Discovery(store, "indexed").GetProperty("complete").GetBoolean().ShouldBeTrue();
        (await HealthAsync(restarted, ct)).Status.ShouldBe(HealthStatus.Healthy);
    }

    /// <summary>An earlier candidate failure survives exact caller cancellation and requires a fresh successful sweep after restart.</summary>
    [Fact]
    public async Task EarlierFailureSurvivesExactCallerCancellationAndResumesAfterRestart()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var store = new InMemoryReadModelStore();
        var logs = new WorksReminderRecoveryLogCapture();
        ReminderTarget[] targets = [.. new[] { "ordered-a", "ordered-b", "ordered-c", "ordered-d" }
            .Select(item => new ReminderTarget(Tenant, "work", item))
            .OrderBy(target => ReminderIdentityCodec.ComputeActorId(target.Tenant, target.Aggregate), StringComparer.Ordinal)];
        IReminderRegistrar registrar = Substitute.For<IReminderRegistrar>();
        var attempted = new List<ReminderTarget>();
        registrar.ConvergeAsync(Arg.Any<ReminderTarget>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            ReminderTarget target = call.Arg<ReminderTarget>();
            attempted.Add(target);
            if (target == targets[0])
                return Task.FromException<ReminderConvergenceResult>(new IOException("private-dependency-secret"));
            if (target != targets[2]) return Task.FromResult(new ReminderConvergenceResult(1, 0, 0, 0, 0));
            caller.Cancel();
            return Task.FromException<ReminderConvergenceResult>(new OperationCanceledException(caller.Token));
        });
        using (ServiceProvider services = Services(store, registrar, logs))
        {
            foreach (ReminderTarget target in targets) await IndexAsync(services, target, ct);
            OperationCanceledException cancelled = await Should.ThrowAsync<OperationCanceledException>(() => RunPassAsync(services, caller.Token));
            cancelled.CancellationToken.ShouldBe(caller.Token);
            attempted.ShouldBe(targets[..3]);
            HealthCheckResult health = await HealthAsync(services, ct);
            health.Status.ShouldBe(HealthStatus.Degraded);
            health.Data["passPending"].ShouldBe(true);
        }
        JsonElement retained = Discovery(store, "indexed");
        retained.GetProperty("complete").GetBoolean().ShouldBeFalse();
        retained.GetProperty("isIncomplete").GetBoolean().ShouldBeTrue();
        retained.GetProperty("reasonCode").GetString().ShouldBe("catalog-unavailable");
        retained.GetProperty("afterKey").GetString().ShouldBe(Tenant + "\0" + ReminderIdentityCodec.ComputeActorId(Tenant, targets[1].Aggregate));
        var failure = logs.Entries.Single(entry => entry.EventId == 200211);
        failure.Properties["ActorId"].ShouldBe(ReminderIdentityCodec.ComputeActorId(Tenant, targets[0].Aggregate));
        failure.Properties["ExceptionType"].ShouldBe("IOException");
        logs.Entries.ShouldNotContain(entry => entry.EventId == 200210);
        AssertSafeDiagnostics(logs);
        byte[] candidates = store.SnapshotRaw("statestore", Prefix + ":tenant:" + Tenant + ":candidates").ShouldNotBeNull();

        IReminderRegistrar healthy = Substitute.For<IReminderRegistrar>();
        var recovered = new List<ReminderTarget>();
        healthy.ConvergeAsync(Arg.Any<ReminderTarget>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            recovered.Add(call.Arg<ReminderTarget>());
            return Task.FromResult(new ReminderConvergenceResult(1, 0, 0, 0, 0));
        });
        using ServiceProvider restarted = Services(store, healthy, new());
        (await HealthAsync(restarted, ct)).Status.ShouldBe(HealthStatus.Degraded);
        object resumed = await RunPassAsync(restarted, ct);
        recovered.ShouldBe(targets[2..]);
        Property<int>(resumed, "Candidates").ShouldBe(2);
        Property<int>(resumed, "Incomplete").ShouldBeGreaterThan(0);
        Discovery(store, "indexed").GetProperty("isIncomplete").GetBoolean().ShouldBeTrue();
        (await HealthAsync(restarted, ct)).Status.ShouldBe(HealthStatus.Degraded);
        recovered.Clear();
        object fresh = await RunPassAsync(restarted, ct);
        recovered.ShouldBe(targets);
        Property<int>(fresh, "Candidates").ShouldBe(4);
        Property<int>(fresh, "Incomplete").ShouldBe(0);
        Discovery(store, "indexed").GetProperty("complete").GetBoolean().ShouldBeTrue();
        Discovery(store, "indexed").GetProperty("isIncomplete").GetBoolean().ShouldBeFalse();
        (await HealthAsync(restarted, ct)).Status.ShouldBe(HealthStatus.Healthy);
        store.SnapshotRaw("statestore", Prefix + ":tenant:" + Tenant + ":candidates").ShouldBe(candidates);
    }

    /// <summary>Only an explicitly resolved covering rebuild restores reminder discovery after terminal projection parking.</summary>
    [Fact]
    public async Task CoveringAuthoritativeRepairRestoresParkedReminderDiscoveryAfterRestart()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string item = "parked-suspension";
        const string operation = "repair-parked-suspension";
        var store = new InMemoryReadModelStore();
        AwaitCondition date = AwaitCondition.DateReached(s_now.AddDays(1));
        IEventPayload[] facts = [new WorkItemCreated(item, 1, new TenantId(Tenant), new WorkItemId(item), new Obligation("parked recovery")),
            new WorkItemSuspended(item, 2, new TenantId(Tenant), new WorkItemId(item), [date])];
        StreamReadPage page = Story48Streams.Page(Tenant, item, facts);
        await BackfillAsync(store, item, facts[..1], ct);
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        var handler = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions
        {
            UseSdkDelivery = true,
            MaxUndecodableEventDispatchesBeforeParking = 1,
        }));
        SharedProjectionScope family = handler.CreateScope(Tenant);
        SharedProjectionLease lease = await coordinator.RegisterWriterAsync(family, handler.OrdinaryWriterId, ct);
        var poison = new SharedProjectionDelivery(item, 2, [0x7b], JsonSerializer.SerializeToUtf8Bytes(2),
            new SharedProjectionControlIndexIntent(WorksReadModelKeys.RuntimeControlIndex));
        (await coordinator.JournalAsync(family, lease, poison, ct)).ShouldBe(SharedProjectionJournalResult.Journaled);
        (await coordinator.CatchUpAsync(family, (delivery, generation, token) =>
            handler.FoldCatchUpAsync(delivery, generation, coordinator, token), ct)).ShouldBe(1);
        SharedProjectionEpochStatus parked = await coordinator.GetStatusAsync(family, ct);
        parked.IsDegraded.ShouldBeTrue();
        parked.ParkingEvidence.ShouldHaveSingleItem().ResolvedByOperationId.ShouldBeNull();
        (await coordinator.ReadGenerationAsync<WorksRuntimeDocument>(family, parked.ActiveGeneration,
            WorksReadModelKeys.RuntimeParkingKey(item), ct)).Value.ShouldNotBeNull().As<WorkItemProjectionParking>().Parked.ShouldBeTrue();
        string actorId = ReminderIdentityCodec.ComputeActorId(Tenant, item);
        string witnessKey = Prefix + ":item:" + actorId;
        var scheduler = (WorksReminderSchedulerProxy)DispatchProxy.Create(SdkType("IReminderScheduler"), typeof(WorksReminderSchedulerProxy));
        IReminderRegistrar registrar = Substitute.For<IReminderRegistrar>();
        ServiceProvider? current = null;
        registrar.ConvergeAsync(Arg.Any<ReminderTarget>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            using IServiceScope scope = current!.CreateScope();
            return (ReminderConvergenceResult)await InvokeAsync(scope.ServiceProvider.GetRequiredService(SdkType("ReminderCoordinator")),
                "ConvergeAsync", actorId, call.Arg<ReminderTarget>(), scheduler, call.Arg<CancellationToken>()).ConfigureAwait(false);
        });
        using (ServiceProvider blocked = Services(store, registrar, new(), page))
        {
            current = blocked;
            using IServiceScope scope = blocked.CreateScope();
            var catalog = await scope.ServiceProvider.GetRequiredService<IReminderTargetCatalog>().ListAsync(null, 256, ct);
            catalog.IsIncomplete.ShouldBeTrue();
            catalog.Sources.ShouldBeEmpty();
            Property<int>(await RunPassAsync(blocked, ct), "Incomplete").ShouldBeGreaterThan(0);
            (await HealthAsync(blocked, ct)).Status.ShouldBe(HealthStatus.Degraded);
        }
        scheduler.Arms.ShouldBeEmpty();
        store.SnapshotRaw("statestore", witnessKey).ShouldBeNull();
        const string insufficientOperation = "repair-without-parked-source";
        const string unrelatedItem = "unrelated-source";
        IEventPayload[] unrelatedFacts = [new WorkItemCreated(unrelatedItem, 1, new TenantId(Tenant),
            new WorkItemId(unrelatedItem), new Obligation("unrelated repair inventory"))];
        await RebuildAsync(store, unrelatedItem, insufficientOperation, unrelatedFacts, ct, async staged =>
        {
            InvalidOperationException premature = await Should.ThrowAsync<InvalidOperationException>(() =>
                staged.ResolveDeliveryConflictsAsync(family, insufficientOperation, ct)).ConfigureAwait(false);
            premature.Message.ShouldBe("The shared rebuild operation or phase does not match the durable epoch.");
            SharedProjectionEpochStatus retained = await new SharedProjectionEpochCoordinator(store, store).GetStatusAsync(family, ct).ConfigureAwait(false);
            retained.IsBuilding.ShouldBeTrue();
            retained.IsDegraded.ShouldBeTrue();
            retained.ParkingEvidence.ShouldBe(parked.ParkingEvidence);
            using ServiceProvider beforePromotion = Services(store, registrar, new(), page);
            current = beforePromotion;
            Property<int>(await RunPassAsync(beforePromotion, ct).ConfigureAwait(false), "Incomplete").ShouldBeGreaterThan(0);
            Discovery(store, "catalog").GetProperty("isIncomplete").GetBoolean().ShouldBeTrue();
            scheduler.Arms.ShouldBeEmpty();
            store.SnapshotRaw("statestore", witnessKey).ShouldBeNull();
        });
        var insufficient = new SharedProjectionEpochCoordinator(store, store);
        InvalidOperationException uncovered = await Should.ThrowAsync<InvalidOperationException>(() =>
            insufficient.ResolveDeliveryConflictsAsync(family, insufficientOperation, ct));
        uncovered.Message.ShouldBe("The authoritative rebuild does not cover retained parking evidence.");
        SharedProjectionEpochStatus omitted = await new SharedProjectionEpochCoordinator(store, store).GetStatusAsync(family, ct);
        omitted.IsBuilding.ShouldBeFalse();
        omitted.IsDegraded.ShouldBeTrue();
        omitted.ParkingEvidence.ShouldBe(parked.ParkingEvidence);
        using (ServiceProvider omittedSource = Services(store, registrar, new(), page))
        {
            current = omittedSource;
            Property<int>(await RunPassAsync(omittedSource, ct), "Incomplete").ShouldBeGreaterThan(0);
            Discovery(store, "catalog").GetProperty("isIncomplete").GetBoolean().ShouldBeTrue();
        }
        scheduler.Arms.ShouldBeEmpty();
        store.SnapshotRaw("statestore", witnessKey).ShouldBeNull();
        await RebuildAsync(store, item, operation, facts, ct);
        var promoted = new SharedProjectionEpochCoordinator(store, store);
        SharedProjectionEpochStatus unresolved = await promoted.GetStatusAsync(family, ct);
        unresolved.ActiveGeneration.ShouldBeGreaterThan(parked.ActiveGeneration);
        unresolved.ParkingEvidence.ShouldHaveSingleItem().ShouldBe(parked.ParkingEvidence[0]);
        unresolved.IsDegraded.ShouldBeTrue();
        using (ServiceProvider stillBlocked = Services(store, registrar, new(), page))
        {
            current = stillBlocked;
            Property<int>(await RunPassAsync(stillBlocked, ct), "Incomplete").ShouldBeGreaterThan(0);
        }
        scheduler.Arms.ShouldBeEmpty();
        store.SnapshotRaw("statestore", witnessKey).ShouldBeNull();
        await promoted.ResolveDeliveryConflictsAsync(family, operation, ct);
        var repaired = new SharedProjectionEpochCoordinator(store, store);
        SharedProjectionEpochStatus resolved = await repaired.GetStatusAsync(family, ct);
        resolved.ParkingEvidence.ShouldHaveSingleItem().ResolvedByOperationId.ShouldBe(operation);
        resolved.IsDegraded.ShouldBeFalse();
        (await repaired.ReadAsync<WorksRuntimeDocument>(family, WorksReadModelKeys.RuntimeParkingKey(item), ct))
            .Value.ShouldNotBeNull().As<WorkItemProjectionParking>().Parked.ShouldBeFalse();
        using (ServiceProvider recovered = Services(store, registrar, new(), page))
        {
            current = recovered;
            using IServiceScope scope = recovered.CreateScope();
            var catalog = await scope.ServiceProvider.GetRequiredService<IReminderTargetCatalog>().ListAsync(null, 256, ct);
            catalog.IsIncomplete.ShouldBeFalse();
            catalog.Sources.ShouldHaveSingleItem().Aggregate.ShouldBe(item);
            object pass = await RunPassAsync(recovered, ct);
            Property<int>(pass, "Armed").ShouldBe(1);
            Property<int>(pass, "Incomplete").ShouldBe(0);
            (await HealthAsync(recovered, ct)).Status.ShouldBe(HealthStatus.Healthy);
        }
        var arm = scheduler.Arms.ShouldHaveSingleItem();
        arm.DueTime.ShouldBe(TimeSpan.FromDays(1));
        byte[] witness = store.SnapshotRaw("statestore", witnessKey).ShouldNotBeNull();
        using JsonDocument state = JsonDocument.Parse(witness);
        JsonElement entry = state.RootElement.GetProperty("entries").EnumerateArray().ShouldHaveSingleItem();
        entry.GetProperty("reminderName").GetString().ShouldBe(arm.Name);
        entry.GetProperty("dueUtc").GetDateTimeOffset().ShouldBe(date.Instant!.Value);
        entry.GetProperty("sourceSequence").GetInt64().ShouldBe(2);
        entry.GetProperty("status").GetString().ShouldBe("Armed");
        using (ServiceProvider restarted = Services(store, registrar, new(), page))
        {
            current = restarted;
            Property<int>(await RunPassAsync(restarted, ct), "Incomplete").ShouldBe(0);
        }
        scheduler.Arms.Count.ShouldBe(1);
        store.SnapshotRaw("statestore", witnessKey).ShouldBe(witness);
    }

    /// <summary>An initially empty sweep cannot strand a suspension whose projection membership arrives later.</summary>
    [Fact]
    public async Task EmptyRegistryIsRevisitedAfterProjectionBackfillWithoutEventWakeup()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var store = new InMemoryReadModelStore();
        const string item = "backfilled-suspension";
        AwaitCondition date = AwaitCondition.DateReached(s_now.AddDays(1));
        IEventPayload[] facts = [new WorkItemCreated(item, 1, new TenantId(Tenant), new WorkItemId(item), new Obligation("backfill recovery")),
            new WorkItemSuspended(item, 2, new TenantId(Tenant), new WorkItemId(item), [date])];
        StreamReadPage page = Story48Streams.Page(Tenant, item, facts);
        var scheduler = (WorksReminderSchedulerProxy)DispatchProxy.Create(SdkType("IReminderScheduler"), typeof(WorksReminderSchedulerProxy));
        IReminderRegistrar registrar = Substitute.For<IReminderRegistrar>();
        ServiceProvider? current = null;
        registrar.ConvergeAsync(Arg.Any<ReminderTarget>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            using IServiceScope scope = current!.CreateScope();
            return (ReminderConvergenceResult)await InvokeAsync(scope.ServiceProvider.GetRequiredService(SdkType("ReminderCoordinator")),
                "ConvergeAsync", ReminderIdentityCodec.ComputeActorId(Tenant, item), call.Arg<ReminderTarget>(), scheduler, call.Arg<CancellationToken>())
                .ConfigureAwait(false);
        });
        using (ServiceProvider empty = Services(store, registrar, new(), page))
        {
            current = empty;
            Property<int>(await RunPassAsync(empty, ct), "Candidates").ShouldBe(0);
            Discovery(store, "catalog").GetProperty("complete").GetBoolean().ShouldBeTrue();
            store.SnapshotRaw("statestore", Prefix + ":control:tenants").ShouldBeNull();
            await BackfillAsync(store, item, facts, ct);
            // Keep the same worker and catalog registration: no restart or event wakeup triggers discovery.
            Property<int>(await RunPassAsync(empty, ct), "Incomplete").ShouldBe(0);
        }
        scheduler.Arms.ShouldHaveSingleItem().DueTime.ShouldBe(TimeSpan.FromDays(1));
        string key = Prefix + ":item:" + ReminderIdentityCodec.ComputeActorId(Tenant, item);
        byte[] witness = store.SnapshotRaw("statestore", key).ShouldNotBeNull();
        using JsonDocument state = JsonDocument.Parse(witness);
        state.RootElement.GetProperty("tenant").GetString().ShouldBe(Tenant);
        state.RootElement.GetProperty("domain").GetString().ShouldBe("work");
        state.RootElement.GetProperty("aggregate").GetString().ShouldBe(item);
        JsonElement entry = state.RootElement.GetProperty("entries").EnumerateArray().ShouldHaveSingleItem();
        entry.GetProperty("dueUtc").GetDateTimeOffset().ShouldBe(date.Instant!.Value);
        entry.GetProperty("status").GetString().ShouldBe("Armed");
        entry.GetProperty("sourceSequence").GetInt64().ShouldBe(2);
        entry.GetProperty("scheduleRevision").GetInt64().ShouldBe(2);
        entry.GetProperty("reminderName").GetString().ShouldBe(scheduler.Arms[0].Name);
        using JsonDocument registry = JsonDocument.Parse(store.SnapshotRaw("statestore", Prefix + ":control:tenants").ShouldNotBeNull());
        registry.RootElement.GetProperty("tenants").EnumerateArray().Select(value => value.GetString()).ShouldBe([Tenant]);
        using JsonDocument candidates = JsonDocument.Parse(store.SnapshotRaw("statestore", Prefix + ":tenant:" + Tenant + ":candidates").ShouldNotBeNull());
        candidates.RootElement.GetProperty("tenant").GetString().ShouldBe(Tenant);
        JsonElement candidate = candidates.RootElement.GetProperty("candidates").EnumerateArray().ShouldHaveSingleItem();
        candidate.GetProperty("domain").GetString().ShouldBe("work");
        candidate.GetProperty("aggregate").GetString().ShouldBe(item);
        candidate.GetProperty("actorId").GetString().ShouldBe(ReminderIdentityCodec.ComputeActorId(Tenant, item));
        scheduler.Held.Clear();
        using (ServiceProvider again = Services(store, registrar, new(), page))
        {
            current = again;
            Property<int>(await RunPassAsync(again, ct), "Candidates").ShouldBeGreaterThanOrEqualTo(1);
        }
        scheduler.Arms.Count.ShouldBe(2);
        store.SnapshotRaw("statestore", key).ShouldBe(witness);
    }

    /// <summary>Disabling the periodic worker is explicit and leaves readiness degraded without claiming a completed pass.</summary>
    [Fact]
    public async Task DisabledRecoveryEmitsExplicitDiagnosticAndStaysDegraded()
    {
        var logs = new WorksReminderRecoveryLogCapture();
        using ServiceProvider services = Services(new(), Substitute.For<IReminderRegistrar>(), logs, enabled: false);
        var worker = (BackgroundService)services.GetRequiredService(SdkType("ReminderReconciler"));
        await worker.StartAsync(TestContext.Current.CancellationToken);
        await worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        logs.Entries.ShouldContain(entry => entry.EventId == 200213);
        logs.Entries.ShouldNotContain(entry => entry.EventId == 200210);
        typeof(WorksHost).Assembly.GetTypes().ShouldNotContain(type => type.Name == "WorksRecoveryLog"
            || type.Name == "ReminderReconciliationService" || type.Name == "DateReminderReconciler" || type.Name == "IndexedPendingDateAwaitSource");
        HealthCheckResult health = await HealthAsync(services, TestContext.Current.CancellationToken);
        health.Status.ShouldBe(HealthStatus.Degraded);
        health.Data["passCompleted"].ShouldBe(false);
        await worker.StopAsync(CancellationToken.None);
    }

    private static ServiceProvider Services(InMemoryReadModelStore store, IReminderRegistrar? registrar,
        WorksReminderRecoveryLogCapture logs, StreamReadPage? page = null, bool enabled = true,
        IActorProxyFactory? actorProxyFactory = null, IReadModelStore? readModelStore = null)
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["APP_API_TOKEN"] = "synthetic-callback-token",
            ["EventStore:Reminders:ReconciliationEnabled"] = enabled.ToString(),
            ["EventStore:Reminders:ReconciliationInterval"] = "00:00:00.050",
            ["EventStore:Reminders:RetryInitialDelay"] = "00:00:00.010",
        }).Build();
        if (actorProxyFactory is not null)
            configuration["EventStore:Reminders:CatalogOperationTimeout"] = "00:00:00.500";

        var services = new ServiceCollection();
        services.AddSingleton(configuration);
        IHostEnvironment environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(Environments.Production);
        services.AddSingleton(environment);
        services.AddLogging(builder => builder.ClearProviders().SetMinimumLevel(LogLevel.Debug).AddProvider(logs));
        services.AddSingleton<IReadModelStore>(readModelStore ?? store);
        services.AddSingleton<IReadModelConditionalEraser>(store);
        services.AddSingleton<TimeProvider>(new Story48FixedTimeProvider(s_now));
        services.AddWorksReminderAndCascadeRecovery(configuration);
        if (registrar is not null)
        {
            services.RemoveAll<IReminderRegistrar>();
            services.AddSingleton(registrar);
        }

        if (actorProxyFactory is not null)
        {
            services.RemoveAll<IActorProxyFactory>();
            services.AddSingleton(actorProxyFactory);
        }

        var gateway = Substitute.For<IEventStoreGatewayClient>();
        gateway.ReadWorkloadStreamAsync(Arg.Any<StreamReadRequest>(), Arg.Any<CancellationToken>()).Returns(_ => page!);
        services.RemoveAll<IEventStoreGatewayClient>();
        services.AddSingleton(gateway);
        ServiceProvider provider = services.BuildServiceProvider();
        EventStoreReminderOptions options = provider.GetRequiredService<IOptions<EventStoreReminderOptions>>().Value;
        options.ActorTypeName.ShouldBe(ActorType);
        options.Workload.ShouldBe("works");
        return provider;
    }

    private static async Task BackfillAsync(InMemoryReadModelStore store, string item, IEventPayload[] facts, CancellationToken ct)
    {
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        var handler = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions()));
        var scope = handler.CreateScope(Tenant);
        var lease = await coordinator.RegisterWriterAsync(scope, handler.OrdinaryWriterId, ct).ConfigureAwait(false);
        for (int index = 0; index < facts.Length; index++)
        {
            long sequence = index + 1;
            var dto = new ProjectionEventDto(facts[index].GetType().Name, JsonSerializer.SerializeToUtf8Bytes(facts[index], facts[index].GetType()),
                "json", sequence, s_now, "backfill-policy", GlobalPosition: sequence);
            var delivery = new SharedProjectionDelivery(item, sequence,
                JsonSerializer.SerializeToUtf8Bytes(new ProjectionRequest(Tenant, "work", item, [dto]), new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                JsonSerializer.SerializeToUtf8Bytes(sequence), new SharedProjectionControlIndexIntent(WorksReadModelKeys.RuntimeControlIndex));
            (await coordinator.JournalAsync(scope, lease, delivery, ct).ConfigureAwait(false)).ShouldBe(SharedProjectionJournalResult.Journaled);
            (await coordinator.CatchUpAsync(scope, (entry, generation, token) => handler.FoldCatchUpAsync(entry, generation, coordinator, token), ct)
                .ConfigureAwait(false)).ShouldBe(1);
            lease = await coordinator.RefreshLeaseAsync(scope, handler.OrdinaryWriterId, ct).ConfigureAwait(false);
        }
    }

    private static async Task RebuildAsync(InMemoryReadModelStore store, string item, string operation, IEventPayload[] facts,
        CancellationToken cancellationToken, Func<SharedProjectionEpochCoordinator, Task>? beforeCommit = null)
    {
        var handler = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions { UseSdkDelivery = true }));
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        var services = new ServiceCollection();
        services.AddSingleton<IReadModelStore>(store);
        services.AddSingleton<IReadModelBatchStore>(store);
        services.AddSingleton<IReadModelBatchStagingStore>(store);
        services.AddSingleton(coordinator);
        services.AddScoped<IAsyncDomainProjectionHandler>(_ => handler);
        using ServiceProvider provider = services.BuildServiceProvider();
        var dispatchOptions = new ProjectionDispatchOptions();
        var hostIdentity = new DomainProjectionIdentityOptions { AppId = "works-test", ServiceVersion = "v1" };
        string catalog = AdminOperationalIndexMetadata.Create(new DiscoveryResult([], []), ["work"], [], [handler],
            hostIdentity.AppId, hostIdentity.ServiceVersion, dispatchOptions, ["work"]).CatalogFingerprint!;
        var identity = new DomainSharedProjectionRebuildIdentity(Tenant, "work", WorksReadModelKeys.RuntimeFamily, operation, catalog);
        ProjectionEventDto[] history = [.. facts.Select((fact, index) => new ProjectionEventDto(fact.GetType().Name,
            JsonSerializer.SerializeToUtf8Bytes(fact, fact.GetType()), "json", index + 1, s_now, "parked-repair", GlobalPosition: index + 1))];
        _ = await coordinator.RegisterWriterAsync(handler.CreateScope(Tenant), handler.OrdinaryWriterId, cancellationToken).ConfigureAwait(false);
        async Task<DomainSharedProjectionRebuildResponse> DispatchAsync(DomainSharedProjectionRebuildRequest request)
        {
            DomainSharedProjectionRebuildResponse response = await DomainSharedProjectionRebuildDispatcher.DispatchAsync(
                provider, request, dispatchOptions, hostIdentity, cancellationToken).ConfigureAwait(false);
            response.Status.ShouldNotBe(ProjectionDispatchStatus.Failed);
            return response;
        }
        _ = await DispatchAsync(new(DomainSharedProjectionRebuildProtocol.Version,
            DomainSharedProjectionRebuildAction.Begin, identity,
            SourceHighWatermarks: new Dictionary<string, long> { [item] = facts.Length },
            CaptureInventoryFingerprint: DomainSharedProjectionRebuildFingerprint.AppendInventory(
                DomainSharedProjectionRebuildFingerprint.EmptyInventory, 0,
                DomainSharedProjectionRebuildFingerprint.ComputeHistory(item, false, history)))).ConfigureAwait(false);
        DomainSharedProjectionRebuildResponse accumulated = await DispatchAsync(new(DomainSharedProjectionRebuildProtocol.Version,
            DomainSharedProjectionRebuildAction.Accumulate, identity, 0, item, Events: history)).ConfigureAwait(false);
        accumulated.AcceptedAggregateCount.ShouldBe(1);
        DomainSharedProjectionRebuildResponse finalized = await DispatchAsync(new(DomainSharedProjectionRebuildProtocol.Version,
            DomainSharedProjectionRebuildAction.Finalize, identity, ExpectedAggregateCount: accumulated.AcceptedAggregateCount,
            ExpectedInventoryFingerprint: accumulated.InventoryFingerprint)).ConfigureAwait(false);
        finalized.Phase.ShouldBe(DomainSharedProjectionRebuildPhase.Finalized);
        (await DispatchAsync(new(DomainSharedProjectionRebuildProtocol.Version,
            DomainSharedProjectionRebuildAction.Stage, identity)).ConfigureAwait(false)).Phase.ShouldBe(DomainSharedProjectionRebuildPhase.Prepared);
        if (beforeCommit is not null) await beforeCommit(coordinator).ConfigureAwait(false);
        (await DispatchAsync(new(DomainSharedProjectionRebuildProtocol.Version,
            DomainSharedProjectionRebuildAction.Commit, identity)).ConfigureAwait(false)).Phase.ShouldBe(DomainSharedProjectionRebuildPhase.Committed);
    }

    private static async Task IndexAsync(IServiceProvider services, ReminderTarget target, CancellationToken ct)
        => _ = await InvokeAsync(services.GetRequiredService(SdkType("ReminderIntentIndex")), "EnsureCandidateAsync", target,
            ReminderIdentityCodec.ComputeActorId(target.Tenant, target.Aggregate), ct).ConfigureAwait(false);

    private static Task<object> RunPassAsync(IServiceProvider services, CancellationToken ct)
        => InvokeAsync(services.GetRequiredService(SdkType("ReminderReconciler")), "RunPassAsync", ct);

    private static Task<HealthCheckResult> HealthAsync(IServiceProvider services, CancellationToken ct)
        => services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations
            .Single(registration => registration.Name == "eventstore-reminders-unresolved").Factory(services)
            .CheckHealthAsync(new HealthCheckContext(), ct);

    private static JsonElement Discovery(InMemoryReadModelStore store, string phase)
    {
        using JsonDocument document = JsonDocument.Parse(store.SnapshotRaw("statestore", Prefix + ":control:tenants:" + phase).ShouldNotBeNull());
        return document.RootElement.Clone();
    }

    private static void AssertSafeDiagnostics(WorksReminderRecoveryLogCapture logs)
    {
        foreach (var entry in logs.Entries.Where(entry => entry.EventId is >= 200200 and <= 200219))
        {
            entry.Exception.ShouldBeNull();
            entry.Message.ShouldNotContain("private-dependency-secret");
            entry.Message.ShouldNotContain(Tenant);
            entry.Message.ShouldNotContain("will be retried");
        }
    }

    private static async Task WaitAsync(Func<bool> condition, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!condition()) await Task.Delay(5, timeout.Token).ConfigureAwait(false);
    }

    private static async Task<object> InvokeAsync(object instance, string method, params object[] arguments)
    {
        var operation = (Task)instance.GetType().GetMethod(method)!.Invoke(instance, arguments)!;
        await operation.ConfigureAwait(false);
        return operation.GetType().GetProperty("Result")?.GetValue(operation) ?? new object();
    }

    private static Type SdkType(string name)
        => typeof(EventStoreReminderOptions).Assembly.GetType("Hexalith.EventStore.DomainService." + name, throwOnError: true)!;

    private static T Property<T>(object instance, string name) => (T)instance.GetType().GetProperty(name)!.GetValue(instance)!;
}
