using System.Text;
using System.Text.Json;

using Hexalith.EventStore.Client.Discovery;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.Contracts.Serialization;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.Testing.Fakes;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.Events.Rejections;
using Hexalith.Works.Contracts.Models;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Projections;
using Hexalith.Works.Projections.Models;
using Hexalith.Works.Projections.SharedRebuild;
using Hexalith.Works.Projections.Strategies;
using Hexalith.Works.Queries;
using Hexalith.Works.Recovery;
using Hexalith.Works.Reminders;
using Hexalith.Works.Runtime;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Shouldly;

namespace Hexalith.Works.IntegrationTests;

/// <summary>Exercises SDK generation rebuilds, retained rollback documents and strict evidence admission.</summary>
public sealed class WorkItemSharedProjectionRebuildHandlerTests
{
    private const string ChildId = "child";
    private const string ParentId = "parent";
    private const string Tenant = "tenant-alpha";

    private static readonly ExecutorBinding Binding = new(
        new PartyId("party-1"),
        Channel.Mcp,
        AuthorityLevel.Coordinate);
    private static readonly Unit Hour = new("hour");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>The SDK-backed item query returns only the opaque conversation id and retains it after a null link.</summary>
    /// <param name="linkedAtCreation">Whether creation establishes the correlation instead of a later link event.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetWorkItemExposesOnlyOpaqueConversationCorrelationAndPreservesItAfterNullLink(bool linkedAtCreation)
    {
        var store = new InMemoryReadModelStore();
        var tenant = new TenantId(Tenant);
        var item = new WorkItemId(ParentId);
        var conversation = new ConversationCorrelationId("conversation-opaque-456");
        ProjectionEventDto[] history =
        [
            Dto(new WorkItemCreated(ParentId, 1, tenant, item, new Obligation("Conversation query"),
                ConversationCorrelationId: linkedAtCreation ? conversation : null), 1),
            .. linkedAtCreation ? Array.Empty<ProjectionEventDto>() :
                [Dto(new ConversationLinked(ParentId, 2, tenant, item, conversation), 2)],
        ];

        await RebuildAsync(store, Tenant, "conversation-query", [(ParentId, history)]).ConfigureAwait(true);
        await AssertConversationViewAsync().ConfigureAwait(true);

        long nextSequence = history.Length + 1;
        history = [.. history, Dto(new ConversationLinked(ParentId, nextSequence, tenant, item, null!), nextSequence)];
        var handler = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions()));
        using ServiceProvider provider = BuildProvider(store, handler);
        DomainSharedProjectionRebuildIdentity identity = Identity(Tenant, "conversation-null-link");
        DomainSharedProjectionRebuildResponse current = await DispatchAsync(provider,
            Begin(identity, [(ParentId, history)])).ConfigureAwait(true);
        current.Status.ShouldBe(ProjectionDispatchStatus.Completed);
        current.Phase.ShouldBe(DomainSharedProjectionRebuildPhase.Accumulating);
        current = await DispatchAsync(provider, Accumulate(identity, 0, ParentId, history)).ConfigureAwait(true);
        current.Status.ShouldBe(ProjectionDispatchStatus.Completed);
        current.Phase.ShouldBe(DomainSharedProjectionRebuildPhase.Accumulating);
        current = await DispatchAsync(provider, Finalize(identity, current)).ConfigureAwait(true);
        current.Status.ShouldBe(ProjectionDispatchStatus.Indeterminate);
        current.ReasonCode.ShouldBe(ProjectionDispatchReasonCodes.HandlerFailure);
        current.Phase.ShouldNotBe(DomainSharedProjectionRebuildPhase.Committed);
        await AssertConversationViewAsync().ConfigureAwait(true);

        async Task AssertConversationViewAsync()
        {
            JsonElement payload = await QueryWorkItemPayloadAsync(store, Tenant, ParentId).ConfigureAwait(true);
            WorkItemView view = payload.Deserialize<WorkItemView>(Web).ShouldNotBeNull();
            view.Found.ShouldBeTrue();
            view.ConversationCorrelationId.ShouldBe(conversation);
            view.LatestAcceptedSourceSequence.ShouldBe(linkedAtCreation ? 1 : 2);
            payload.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal).ShouldBe(
                new[] { "conversationCorrelationId", "done", "estimated", "found", "latestAcceptedSourceSequence",
                    "parent", "remaining", "status", "tenantId", "unit", "workItemId" });
            JsonProperty correlation = payload.GetProperty("conversationCorrelationId").EnumerateObject().ShouldHaveSingleItem();
            correlation.Name.ShouldBe("value");
            correlation.Value.GetString().ShouldBe(conversation.Value);
        }
    }

    [Fact]
    public async Task Sdk_rebuild_stages_without_visibility_then_atomically_converges_and_preserves_rollback_keys()
    {
        var store = new InMemoryReadModelStore();
        WorkItemRollUp staleParent = RollUp(Tenant, ParentId, 99m);
        var staleParentItem = new WhatsNextItem(
            new TenantId(Tenant),
            new WorkItemId(ParentId),
            WorkItemStatus.Assigned,
            null,
            null,
            Binding,
            new OwnRemaining(99m, Hour),
            new RolledRemaining(99m, Hour),
            [new RolledRemaining(99m, Hour)],
            [],
            1);
        WorksWhatsNextTenantIndex legacyIndex = JsonSerializer.Deserialize<WorksWhatsNextTenantIndex>(
            JsonSerializer.Serialize(new
            {
                items = new Dictionary<string, WhatsNextItem> { [ParentId] = staleParentItem },
                lastSequences = new Dictionary<string, long> { [ParentId] = 1 },
            }, Web),
            Web).ShouldNotBeNull();
        await store.SaveAsync(
            WorksReadModelKeys.StateStoreName,
            WorksReadModelKeys.WhatsNextIndexKey(Tenant),
            legacyIndex,
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        await store.SaveAsync(
            WorksReadModelKeys.StateStoreName,
            WorksReadModelKeys.RollUpKey(Tenant, ParentId),
            staleParent,
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        await store.SaveAsync(
            WorksReadModelKeys.StateStoreName,
            WorksReadModelKeys.RollUpKey(Tenant, ChildId),
            RollUp(Tenant, ChildId, 88m),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        var handler = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions { UseSdkDelivery = true }));
        using ServiceProvider provider = BuildProvider(store, handler);
        SharedProjectionEpochCoordinator coordinator = provider.GetRequiredService<SharedProjectionEpochCoordinator>();
        DomainSharedProjectionRebuildIdentity identity = Identity(Tenant, "rebuild-parented-create");
        await RebuildAsync(store, Tenant, "seed-last-committed", [(ParentId, ParentHistory(Tenant, estimate: 99m))]);
        SharedProjectionEpochStatus seeded = await coordinator.GetStatusAsync(handler.CreateScope(Tenant),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        seeded.IsBuilding.ShouldBeFalse();
        seeded.ActiveGeneration.ShouldBeGreaterThan(0);
        CancellationToken ct = TestContext.Current.CancellationToken;
        SharedProjectionScope scope = handler.CreateScope(Tenant);
        SharedProjectionLease oldLease = await coordinator.RefreshLeaseAsync(scope, handler.OrdinaryWriterId, ct);
        string[] rollbackKeys = [WorksReadModelKeys.WhatsNextIndexKey(Tenant),
            WorksReadModelKeys.RollUpKey(Tenant, ParentId), WorksReadModelKeys.RollUpKey(Tenant, ChildId)];
        var rollbackEtags = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string key in rollbackKeys)
        {
            var retained = await store.GetAsync<System.Text.Json.Nodes.JsonObject>(WorksReadModelKeys.StateStoreName, key, ct);
            rollbackEtags.Add(key, retained.ETag.ShouldNotBeNull());
        }
        ProjectionEventDto[] parentCapture = [.. ParentHistory(Tenant, estimate: 99m),
            Dto(new ReEstimated(ParentId, 3, new TenantId(Tenant), new WorkItemId(ParentId), 10m, Hour), 3)];
        DomainSharedProjectionRebuildResponse current = await DispatchAsync(provider, Begin(identity,
            [(ChildId, ChildHistory(Tenant)), (ParentId, parentCapture)])).ConfigureAwait(true);
        current = await DispatchAsync(provider, Accumulate(identity, 0, ChildId, ChildHistory(Tenant))).ConfigureAwait(true);
        DomainSharedProjectionRebuildResponse duplicate = await DispatchAsync(
            provider,
            Accumulate(identity, 0, ChildId, ChildHistory(Tenant))).ConfigureAwait(true);
        duplicate.Status.ShouldBe(ProjectionDispatchStatus.AlreadyCompleted);
        current = await DispatchAsync(provider, Accumulate(identity, 1, ParentId, parentCapture)).ConfigureAwait(true);
        current = await DispatchAsync(provider, Finalize(identity, current)).ConfigureAwait(true);
        current.Phase.ShouldBe(DomainSharedProjectionRebuildPhase.Finalized);

        current = await DispatchAsync(provider, Lifecycle(identity, DomainSharedProjectionRebuildAction.Stage)).ConfigureAwait(true);

        current.Phase.ShouldBe(DomainSharedProjectionRebuildPhase.Prepared);
        (await ReadCurrentIndexAsync(store, Tenant)).MemberWorkItemIds.ShouldBe([ParentId]);
        await AssertRetainedRollbackDocumentsAsync(store).ConfigureAwait(true);
        WorkItemView stagedView = await QueryWorkItemAsync(store, Tenant, ParentId).ConfigureAwait(true);
        stagedView.Found.ShouldBeTrue();
        stagedView.Estimated.ShouldBe(99m);
        IReadOnlyList<WhatsNextItem> stagedQueue = await QueryWhatsNextAsync(store, Tenant).ConfigureAwait(true);
        stagedQueue.ShouldHaveSingleItem().RolledRemaining.ShouldBe(new RolledRemaining(99m, Hour));
        SharedProjectionEpochStatus staged = await coordinator.GetStatusAsync(handler.CreateScope(Tenant),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        staged.IsBuilding.ShouldBeTrue();
        staged.ActiveGeneration.ShouldBe(seeded.ActiveGeneration);

        current = await DispatchAsync(provider, Lifecycle(identity, DomainSharedProjectionRebuildAction.Commit)).ConfigureAwait(true);

        current.Phase.ShouldBe(DomainSharedProjectionRebuildPhase.Committed);
        current.Status.ShouldBe(ProjectionDispatchStatus.Completed);
        WorkItemRollUp parent = await ReadCurrentRollUpAsync(store, Tenant, ParentId).ConfigureAwait(true);
        parent.OwnRemaining.ShouldBe(new OwnRemaining(10m, Hour));
        parent.RolledRemaining.ShouldBe(new RolledRemaining(13m, Hour));
        parent.RolledRemainingByUnit.ShouldBe([new RolledRemaining(13m, Hour)]);
        parent.ChildWorkItemIds.ShouldBe([new WorkItemId(ChildId)]);
        parent.ExposedChildCount.ShouldBe(1);
        WorkItemRollUp child = await ReadCurrentRollUpAsync(store, Tenant, ChildId).ConfigureAwait(true);
        child.OwnEffort.ShouldBe(new WorkItemEffort(4m, Hour, 1m));
        child.RolledRemaining.ShouldBe(new RolledRemaining(3m, Hour));
        child.Parent.ShouldBe(new ParentWorkItemReference(new TenantId(Tenant), new WorkItemId(ParentId)));

        WorksWhatsNextTenantIndex index = await ReadCurrentIndexAsync(store, Tenant).ConfigureAwait(true);
        index.SchemaVersion.ShouldBe(WorksReadModelKeys.CurrentSchemaVersion);
        index.MemberWorkItemIds.ShouldBe([ChildId, ParentId]);
        index.Items[ParentId].RolledRemaining.ShouldBe(new RolledRemaining(13m, Hour));
        index.Items[ChildId].RolledRemaining.ShouldBe(new RolledRemaining(3m, Hour));
        (await QueryWhatsNextAsync(store, Tenant).ConfigureAwait(true)).Count.ShouldBe(2);
        (await QueryWorkItemAsync(store, Tenant, ParentId).ConfigureAwait(true)).Found.ShouldBeTrue();

        // The SDK promotion never rewrites the retained-host rollback documents, and leaves no capture pending.
        await AssertRetainedRollbackDocumentsAsync(store).ConfigureAwait(true);
        SharedProjectionEpochStatus committed = await coordinator.GetStatusAsync(handler.CreateScope(Tenant),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        committed.IsBuilding.ShouldBeFalse();
        committed.IsAborting.ShouldBeFalse();
        committed.PendingDeliveryCount.ShouldBe(0);
        committed.ActiveGeneration.ShouldBeGreaterThan(seeded.ActiveGeneration);

        var next = Dto(new ReEstimated(ParentId, 4, new TenantId(Tenant), new WorkItemId(ParentId), 15m, Hour), 4);
        var delivery = new SharedProjectionDelivery(ParentId, 4,
            JsonSerializer.SerializeToUtf8Bytes(new ProjectionRequest(Tenant, "work", ParentId, [next]), Web),
            JsonSerializer.SerializeToUtf8Bytes(4), new SharedProjectionControlIndexIntent(WorksReadModelKeys.RuntimeControlIndex),
            OwnerSequenceNumber: next.SequenceNumber);
        var checkpointBefore = (await coordinator.GetCheckpointAsync(scope, ParentId, ct)).ShouldNotBeNull();
        checkpointBefore.OwnerSequenceNumber.ShouldBe(3);
        (await coordinator.JournalAsync(scope, oldLease, delivery, ct)).ShouldBe(SharedProjectionJournalResult.StaleLease);
        (await ReadCurrentRollUpAsync(store, Tenant, ParentId)).RolledRemaining.ShouldBe(new RolledRemaining(13m, Hour));
        (await coordinator.GetStatusAsync(scope, ct)).PendingDeliveryCount.ShouldBe(0);
        var checkpointAfterRefusal = (await coordinator.GetCheckpointAsync(scope, ParentId, ct)).ShouldNotBeNull();
        checkpointAfterRefusal.Position.ShouldBe(checkpointBefore.Position);
        checkpointAfterRefusal.OwnerSequenceNumber.ShouldBe(checkpointBefore.OwnerSequenceNumber);
        var currentLease = await coordinator.RefreshLeaseAsync(scope, handler.OrdinaryWriterId, ct);
        (await coordinator.JournalAsync(scope, currentLease, delivery, ct)).ShouldBe(SharedProjectionJournalResult.Journaled);
        _ = await coordinator.CatchUpAsync(scope,
            (entry, generation, token) => handler.FoldCatchUpAsync(entry, generation, coordinator, token), ct);
        (await ReadCurrentRollUpAsync(store, Tenant, ParentId)).RolledRemaining.ShouldBe(new RolledRemaining(18m, Hour));
        (await QueryWorkItemAsync(store, Tenant, ParentId)).LatestAcceptedSourceSequence.ShouldBe(4);
        (await coordinator.GetCheckpointAsync(scope, ParentId, ct)).ShouldNotBeNull().OwnerSequenceNumber.ShouldBe(4);
        await AssertRetainedRollbackDocumentsAsync(store);
        foreach (string key in rollbackKeys)
        {
            var retained = await store.GetAsync<System.Text.Json.Nodes.JsonObject>(WorksReadModelKeys.StateStoreName, key, ct);
            retained.ETag.ShouldBe(rollbackEtags[key]);
        }

        async Task AssertRetainedRollbackDocumentsAsync(InMemoryReadModelStore retained)
        {
            (await retained.GetAsync<WorkItemRollUp>(
                WorksReadModelKeys.StateStoreName,
                WorksReadModelKeys.RollUpKey(Tenant, ParentId),
                TestContext.Current.CancellationToken).ConfigureAwait(true)).Value.ShouldNotBeNull()
                .RolledRemaining.ShouldBe(new RolledRemaining(99m, Hour));
            (await retained.GetAsync<WorkItemRollUp>(
                WorksReadModelKeys.StateStoreName,
                WorksReadModelKeys.RollUpKey(Tenant, ChildId),
                TestContext.Current.CancellationToken).ConfigureAwait(true)).Value.ShouldNotBeNull()
                .RolledRemaining.ShouldBe(new RolledRemaining(88m, Hour));
            WorksWhatsNextTenantIndex retainedIndex = (await retained.GetAsync<WorksWhatsNextTenantIndex>(
                WorksReadModelKeys.StateStoreName,
                WorksReadModelKeys.WhatsNextIndexKey(Tenant),
                TestContext.Current.CancellationToken).ConfigureAwait(true)).Value.ShouldNotBeNull();
            retainedIndex.Items[ParentId].RolledRemaining.ShouldBe(new RolledRemaining(99m, Hour));
            retainedIndex.LastSequences[ParentId].ShouldBe(1);
        }
    }

    [Theory]
    [InlineData("hour")]
    [InlineData("point")]
    [InlineData(null)]
    public async Task Missing_child_keeps_reliable_local_shapes_but_refuses_both_rolled_shapes(string? spawnUnit)
    {
        var store = new InMemoryReadModelStore();
        var spawnEffort = spawnUnit is null ? null : new WorkItemEffort(4m, new Unit(spawnUnit));
        await RebuildAsync(
            store,
            Tenant,
            "rebuild-missing-child",
            [(ParentId, ParentWithSpawnHistory(Tenant, spawnEffort))]).ConfigureAwait(true);

        WorkItemRollUp missing = await ReadCurrentRollUpAsync(store, Tenant, ParentId).ConfigureAwait(true);
        missing.Status.ShouldBe(WorkItemStatus.Assigned);
        missing.OwnEffort.ShouldBe(new WorkItemEffort(10m, Hour));
        missing.ChildWorkItemIds.ShouldBe([new WorkItemId(ChildId)]);
        missing.ExposedChildCount.ShouldBe(1);
        missing.RolledRemaining.ShouldBeNull();
        missing.RolledRemainingByUnit.ShouldBeEmpty();
        var queued = (await ReadCurrentIndexAsync(store, Tenant).ConfigureAwait(true)).Items[ParentId];
        queued.RolledRemaining.ShouldBeNull();
        queued.RolledRemainingByUnit.ShouldBeEmpty();
    }

    [Fact]
    public async Task Malformed_child_refuses_the_rebuild_and_keeps_the_last_committed_generation_served()
    {
        var store = new InMemoryReadModelStore();
        ProjectionEventDto malformedCreate = new(
            nameof(WorkItemCreated),
            [0x7B],
            "json",
            1,
            DateTimeOffset.UnixEpoch,
            "corr-1")
        { GlobalPosition = 1 };
        await RefuseRebuildAsync(
            store,
            Tenant,
            "rebuild-malformed-child",
            [
                (ChildId, new[] { malformedCreate }),
                (ParentId, ParentWithSpawnHistory(Tenant, new WorkItemEffort(4m, Hour))),
            ]).ConfigureAwait(true);
    }

    [Fact]
    public async Task Malformed_nested_child_relationship_keeps_prior_local_fields_and_refuses_rolled_shapes()
    {
        var tenant = new TenantId(Tenant);
        var parent = new WorkItemId(ParentId);
        ProjectionEventDto malformedRelationship = Dto(
            new ChildSpawned(
                ParentId,
                3,
                tenant,
                parent,
                null!,
                new Obligation("Malformed child"),
                new WorkItemEffort(4m, Hour)),
            3);
        var store = new InMemoryReadModelStore();

        await RebuildAsync(
            store,
            Tenant,
            "rebuild-malformed-relationship",
            [(ParentId,
            [
                Dto(new WorkItemCreated(ParentId, 1, tenant, parent, new Obligation("Parent"), new WorkItemEffort(10m, Hour)), 1),
                Dto(new WorkItemAssigned(ParentId, 2, tenant, parent, Binding), 2),
                malformedRelationship,
            ])]).ConfigureAwait(true);

        WorkItemRollUp result = await ReadCurrentRollUpAsync(store, Tenant, ParentId).ConfigureAwait(true);
        result.Status.ShouldBe(WorkItemStatus.Assigned);
        result.OwnEffort.ShouldBe(new WorkItemEffort(10m, Hour));
        result.OwnRemaining.ShouldBe(new OwnRemaining(10m, Hour));
        result.RolledRemaining.ShouldBeNull();
        result.RolledRemainingByUnit.ShouldBeEmpty();
    }

    [Fact]
    public async Task Foreign_payload_identity_refuses_sdk_rebuild_and_keeps_the_last_committed_generation_served()
    {
        var tenant = new TenantId(Tenant);
        var item = new WorkItemId(ChildId);
        var store = new InMemoryReadModelStore();
        await RefuseRebuildAsync(
            store,
            Tenant,
            "rebuild-foreign-payload-identity",
            [(ChildId,
            [
                Dto(new WorkItemCreated(
                    ChildId,
                    1,
                    tenant,
                    item,
                    new Obligation("Child"),
                    new WorkItemEffort(4m, Hour)), 1),
                Dto(new WorkItemAssigned(ChildId, 2, tenant, item, Binding), 2),
                Dto(new ProgressReported(
                    "foreign-work",
                    3,
                    new TenantId("tenant-foreign"),
                    new WorkItemId("foreign-work"),
                    1m,
                    Hour), 3),
            ])]).ConfigureAwait(true);
    }

    [Fact]
    public async Task Foreign_parent_relationship_preserves_child_local_fields_but_refuses_rolled_shapes()
    {
        var tenant = new TenantId(Tenant);
        var child = new WorkItemId(ChildId);
        var store = new InMemoryReadModelStore();
        await RebuildAsync(
            store,
            Tenant,
            "rebuild-foreign-parent",
            [(ChildId,
            [
                Dto(new WorkItemCreated(
                    ChildId,
                    1,
                    tenant,
                    child,
                    new Obligation("Child"),
                    new WorkItemEffort(4m, Hour),
                    Parent: new ParentWorkItemReference(new TenantId("tenant-foreign"), new WorkItemId(ParentId))), 1),
                Dto(new WorkItemAssigned(ChildId, 2, tenant, child, Binding), 2),
            ])]).ConfigureAwait(true);

        WorkItemRollUp result = await ReadCurrentRollUpAsync(store, Tenant, ChildId).ConfigureAwait(true);
        result.Status.ShouldBe(WorkItemStatus.Assigned);
        result.OwnEffort.ShouldBe(new WorkItemEffort(4m, Hour));
        result.Parent.ShouldNotBeNull().TenantId.Value.ShouldBe("tenant-foreign");
        result.RolledRemaining.ShouldBeNull();
        result.RolledRemainingByUnit.ShouldBeEmpty();
    }

    [Fact]
    public async Task Cycle_and_multiple_parent_relationships_conserve_local_fields_and_refuse_rolled_shapes()
    {
        const string firstParentId = "parent-a";
        const string secondParentId = "parent-b";
        const string cycleFirstId = "cycle-a";
        const string cycleSecondId = "cycle-b";
        var tenant = new TenantId(Tenant);
        var store = new InMemoryReadModelStore();

        ProjectionEventDto[] CreatedWithParent(string aggregateId, string parentId, decimal estimate, long sequence = 1)
            =>
            [
                Dto(new WorkItemCreated(
                    aggregateId,
                    sequence,
                    tenant,
                    new WorkItemId(aggregateId),
                    new Obligation(aggregateId),
                    new WorkItemEffort(estimate, Hour),
                    Parent: new ParentWorkItemReference(tenant, new WorkItemId(parentId))), sequence),
            ];

        ProjectionEventDto[] ParentHistoryFor(string aggregateId, decimal estimate)
            =>
            [
                Dto(new WorkItemCreated(
                    aggregateId,
                    1,
                    tenant,
                    new WorkItemId(aggregateId),
                    new Obligation(aggregateId),
                    new WorkItemEffort(estimate, Hour)), 1),
            ];

        ProjectionEventDto[] multipleParentChild =
        [
            .. CreatedWithParent(ChildId, firstParentId, 3m),
            .. CreatedWithParent(ChildId, secondParentId, 3m, sequence: 2),
        ];
        await RebuildAsync(
            store,
            Tenant,
            "rebuild-invalid-graphs",
            [
                (ChildId, multipleParentChild),
                (cycleFirstId, CreatedWithParent(cycleFirstId, cycleSecondId, 5m)),
                (cycleSecondId, CreatedWithParent(cycleSecondId, cycleFirstId, 6m)),
                (firstParentId, ParentHistoryFor(firstParentId, 7m)),
                (secondParentId, ParentHistoryFor(secondParentId, 8m)),
            ]).ConfigureAwait(true);

        foreach ((string id, decimal estimate) in new[]
        {
            (ChildId, 3m),
            (cycleFirstId, 5m),
            (cycleSecondId, 6m),
            (firstParentId, 7m),
            (secondParentId, 8m),
        })
        {
            WorkItemRollUp result = await ReadCurrentRollUpAsync(store, Tenant, id).ConfigureAwait(true);
            result.OwnEffort.ShouldBe(new WorkItemEffort(estimate, Hour));
            result.RolledRemaining.ShouldBeNull();
            result.RolledRemainingByUnit.ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task Authoritative_membership_makes_unlisted_current_schema_documents_query_unreachable()
    {
        const string orphanId = "orphan";
        var store = new InMemoryReadModelStore();
        await store.SaveAsync(
            WorksReadModelKeys.StateStoreName,
            WorksReadModelKeys.CurrentRollUpKey(Tenant, orphanId),
            RollUp(Tenant, orphanId, 77m),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        await store.SaveAsync(
            WorksReadModelKeys.StateStoreName,
            WorksReadModelKeys.CurrentWhatsNextIndexKey(Tenant),
            new WorksWhatsNextTenantIndex
            {
                SchemaVersion = WorksReadModelKeys.CurrentSchemaVersion,
                MemberWorkItemIds = [orphanId],
                LastSequences = { [orphanId] = 1 },
            },
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        await RebuildAsync(
            store,
            Tenant,
            "rebuild-prunes-membership",
            [(ParentId, ParentHistory(Tenant))]).ConfigureAwait(true);

        WorksWhatsNextTenantIndex index = await ReadCurrentIndexAsync(store, Tenant).ConfigureAwait(true);
        index.MemberWorkItemIds.ShouldBe([ParentId]);
        index.Items.ShouldContainKey(ParentId);
        index.Items.ShouldNotContainKey(orphanId);
        (await QueryWorkItemAsync(store, Tenant, orphanId).ConfigureAwait(true)).Found.ShouldBeFalse();
        (await store.GetAsync<WorkItemRollUp>(
            WorksReadModelKeys.StateStoreName,
            WorksReadModelKeys.CurrentRollUpKey(Tenant, orphanId),
            TestContext.Current.CancellationToken).ConfigureAwait(true)).Value.ShouldNotBeNull();
    }

    /// <summary>Authoritative rebuilds prune removed date-await members from the selected family and recovery discovery.</summary>
    [Fact]
    public async Task Authoritative_rebuild_prunes_orphaned_pending_awaits_and_recovery_discovery()
    {
        const string orphanId = "orphan-await";
        CancellationToken ct = TestContext.Current.CancellationToken;
        var store = new InMemoryReadModelStore();
        var tenant = new TenantId(Tenant);
        var due = new DateTimeOffset(2035, 1, 1, 0, 0, 0, TimeSpan.Zero);
        AwaitCondition dateAwait = AwaitCondition.DateReached(due);
        ProjectionEventDto[] retained =
        [
            Dto(new WorkItemCreated(ParentId, 1, tenant, new WorkItemId(ParentId), new Obligation("Retained await")), 1),
            Dto(new WorkItemSuspended(ParentId, 2, tenant, new WorkItemId(ParentId), [dateAwait]), 2),
        ];
        ProjectionEventDto[] orphan =
        [
            Dto(new WorkItemCreated(orphanId, 1, tenant, new WorkItemId(orphanId), new Obligation("Removed await")), 1),
            Dto(new WorkItemSuspended(orphanId, 2, tenant, new WorkItemId(orphanId), [dateAwait]), 2),
        ];
        var legacyPending = new PendingDateAwaitTenantIndex
        {
            Entries = { [orphanId] = [new PendingDateAwait(Tenant, orphanId, due, dateAwait.CorrelationKey)] },
            LastSequences = { [orphanId] = 99 },
        };
        var legacyRegistry = new PendingDateAwaitTenantRegistry { Tenants = [Tenant] };
        await store.SaveAsync(WorksReadModelKeys.StateStoreName, WorksReadModelKeys.PendingDateAwaitIndexKey(Tenant),
            legacyPending, ct).ConfigureAwait(true);
        await store.SaveAsync(WorksReadModelKeys.StateStoreName, WorksReadModelKeys.PendingDateAwaitRegistryKey,
            legacyRegistry, ct).ConfigureAwait(true);

        await RebuildAsync(store, Tenant, "seed-pending-members", [(ParentId, retained), (orphanId, orphan)]).ConfigureAwait(true);
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        SharedProjectionScope scope = new WorkItemSharedProjectionRebuildHandler().CreateScope(Tenant);
        var before = await WorksRuntimeIndexReader.ReadAsync(coordinator, scope, ct)
            .ConfigureAwait(true);
        PendingDateAwaitTenantIndex seeded = before.Value.ShouldNotBeNull().Indexes.PendingDate;
        seeded.Entries.Keys.Order(StringComparer.Ordinal).ShouldBe([orphanId, ParentId]);
        seeded.LastSequences.Count.ShouldBe(2);
        var previousDiscovery = await new WorksProcessSourceCatalog(coordinator).ListAsync(null, 256, ct).ConfigureAwait(true);
        previousDiscovery.IsIncomplete.ShouldBeFalse();
        previousDiscovery.Sources.Select(source => source.Aggregate).ShouldBe([orphanId, ParentId]);

        await RebuildAsync(store, Tenant, "prune-pending-member", [(ParentId, retained)]).ConfigureAwait(true);

        // Reconstruct readers so pruning is proved against the committed generation, not a retained object.
        var restarted = new SharedProjectionEpochCoordinator(store, store);
        var after = await WorksRuntimeIndexReader.ReadAsync(restarted, scope, ct)
            .ConfigureAwait(true);
        after.IsAvailable.ShouldBeTrue();
        after.Generation.ShouldBeGreaterThan(before.Generation);
        PendingDateAwaitTenantIndex selected = after.Value.ShouldNotBeNull().Indexes.PendingDate;
        selected.Entries.Keys.ShouldBe([ParentId]);
        selected.Entries[ParentId].ShouldHaveSingleItem().ShouldBe(new PendingDateAwait(Tenant, ParentId, due, dateAwait.CorrelationKey));
        selected.LastSequences.Keys.ShouldBe([ParentId]);
        selected.LastSequences[ParentId].ShouldBe(2);
        var discovery = await new WorksProcessSourceCatalog(restarted).ListAsync(null, 256, ct).ConfigureAwait(true);
        discovery.IsIncomplete.ShouldBeFalse();
        discovery.NextKey.ShouldBeNull();
        discovery.Sources.ShouldHaveSingleItem().Aggregate.ShouldBe(ParentId);
        (await QueryWorkItemAsync(store, Tenant, orphanId).ConfigureAwait(true)).Found.ShouldBeFalse();

        // A nonempty replacement inventory can remove every dated member without omitting the empty pending document.
        const string neutralId = "member-without-date";
        ProjectionEventDto[] neutralHistory = [Dto(new WorkItemCreated(neutralId, 1, tenant,
            new WorkItemId(neutralId), new Obligation("No date await")), 1)];
        await RebuildAsync(store, Tenant, "prune-last-pending-await", [(neutralId, neutralHistory)]).ConfigureAwait(true);
        var emptyReader = new SharedProjectionEpochCoordinator(store, store);
        var emptyRead = await WorksRuntimeIndexReader.ReadAsync(emptyReader, scope, ct)
            .ConfigureAwait(true);
        emptyRead.IsAvailable.ShouldBeTrue();
        emptyRead.IsStale.ShouldBeFalse();
        emptyRead.Generation.ShouldBeGreaterThan(after.Generation);
        PendingDateAwaitTenantIndex emptyPending = emptyRead.Value.ShouldNotBeNull().Indexes.PendingDate;
        emptyPending.Entries.ShouldBeEmpty();
        emptyPending.LastSequences.ShouldBeEmpty();
        (await ReadCurrentIndexAsync(store, Tenant).ConfigureAwait(true)).MemberWorkItemIds.ShouldBe([neutralId]);
        var emptyDiscovery = await new WorksProcessSourceCatalog(emptyReader).ListAsync(null, 256, ct).ConfigureAwait(true);
        emptyDiscovery.IsIncomplete.ShouldBeFalse();
        emptyDiscovery.NextKey.ShouldBeNull();
        emptyDiscovery.Sources.ShouldHaveSingleItem().Aggregate.ShouldBe(neutralId);

        // Historical rollback discovery records remain intact while selected recovery ignores them.
        PendingDateAwaitTenantIndex rollbackPending = (await store.GetAsync<PendingDateAwaitTenantIndex>(
            WorksReadModelKeys.StateStoreName, WorksReadModelKeys.PendingDateAwaitIndexKey(Tenant), ct).ConfigureAwait(true))
            .Value.ShouldNotBeNull();
        JsonSerializer.Serialize(rollbackPending, Web).ShouldBe(JsonSerializer.Serialize(legacyPending, Web));
        PendingDateAwaitTenantRegistry rollbackRegistry = (await store.GetAsync<PendingDateAwaitTenantRegistry>(
            WorksReadModelKeys.StateStoreName, WorksReadModelKeys.PendingDateAwaitRegistryKey, ct).ConfigureAwait(true))
            .Value.ShouldNotBeNull();
        JsonSerializer.Serialize(rollbackRegistry, Web).ShouldBe(JsonSerializer.Serialize(legacyRegistry, Web));
    }

    [Fact]
    public async Task Abort_retry_and_colliding_tenant_ids_preserve_atomicity_and_tenant_isolation()
    {
        var store = new InMemoryReadModelStore();
        var handler = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions { UseSdkDelivery = true }));
        using ServiceProvider provider = BuildProvider(store, handler);
        DomainSharedProjectionRebuildIdentity abortedIdentity = Identity(Tenant, "rebuild-aborted");
        DomainSharedProjectionRebuildResponse current = await DispatchAsync(provider, Begin(abortedIdentity, [(ParentId, ParentHistory(Tenant))])).ConfigureAwait(true);
        current = await DispatchAsync(provider, Accumulate(abortedIdentity, 0, ParentId, ParentHistory(Tenant))).ConfigureAwait(true);
        current = await DispatchAsync(provider, Finalize(abortedIdentity, current)).ConfigureAwait(true);
        _ = await DispatchAsync(provider, Lifecycle(abortedIdentity, DomainSharedProjectionRebuildAction.Stage)).ConfigureAwait(true);
        current = await DispatchAsync(provider, Lifecycle(abortedIdentity, DomainSharedProjectionRebuildAction.Abort)).ConfigureAwait(true);
        current.Phase.ShouldBe(DomainSharedProjectionRebuildPhase.Aborted);
        SharedProjectionEpochCoordinator coordinator = provider.GetRequiredService<SharedProjectionEpochCoordinator>();
        SharedProjectionEpochStatus aborted = await coordinator.GetStatusAsync(handler.CreateScope(Tenant),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        aborted.IsBuilding.ShouldBeFalse();
        aborted.ActiveGeneration.ShouldBe(0);
        (await coordinator.ReadAsync<WorksRuntimeDocument>(handler.CreateScope(Tenant), WorksReadModelKeys.RuntimeQueueKey,
            TestContext.Current.CancellationToken).ConfigureAwait(true)).Value.ShouldBeNull();

        await RebuildAsync(
            store,
            Tenant,
            "rebuild-tenant-a",
            [(ParentId, ParentHistory(Tenant, estimate: 10m))]).ConfigureAwait(true);
        const string otherTenant = "tenant-beta";
        await RebuildAsync(
            store,
            otherTenant,
            "rebuild-tenant-b",
            [(ParentId, ParentHistory(otherTenant, estimate: 3m))]).ConfigureAwait(true);

        WorkItemRollUp tenantA = await ReadCurrentRollUpAsync(store, Tenant, ParentId).ConfigureAwait(true);
        WorkItemRollUp tenantB = await ReadCurrentRollUpAsync(store, otherTenant, ParentId).ConfigureAwait(true);
        tenantA.TenantId.Value.ShouldBe(Tenant);
        tenantA.RolledRemaining.ShouldBe(new RolledRemaining(10m, Hour));
        tenantB.TenantId.Value.ShouldBe(otherTenant);
        tenantB.RolledRemaining.ShouldBe(new RolledRemaining(3m, Hour));
        (await QueryWorkItemAsync(store, Tenant, ParentId).ConfigureAwait(true)).Estimated.ShouldBe(10m);
        (await QueryWorkItemAsync(store, otherTenant, ParentId).ConfigureAwait(true)).Estimated.ShouldBe(3m);
    }



    [Fact]
    public async Task Empty_authoritative_inventory_is_refused_instead_of_blanking_the_tenant()
    {
        var store = new InMemoryReadModelStore();
        await store.SaveAsync(
            WorksReadModelKeys.StateStoreName,
            WorksReadModelKeys.RollUpKey(Tenant, ParentId),
            RollUp(Tenant, ParentId, 42m),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        var handler = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions { UseSdkDelivery = true }));
        DomainSharedProjectionRebuildIdentity identity = Identity(Tenant, "rebuild-empty-inventory");
        DomainSharedProjectionRebuildCandidate empty = await handler
            .CreateEmptyCandidateAsync(identity, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        _ = await Should.ThrowAsync<InvalidOperationException>(
            () => handler.FinalizeAsync(identity, empty, TestContext.Current.CancellationToken)).ConfigureAwait(true);

        // Through the SDK dispatcher, an empty inventory cannot replace the last committed generation.
        await RefuseRebuildAsync(store, Tenant, "rebuild-empty-inventory", []).ConfigureAwait(true);
        (await store.GetAsync<WorkItemRollUp>(
            WorksReadModelKeys.StateStoreName,
            WorksReadModelKeys.RollUpKey(Tenant, ParentId),
            TestContext.Current.CancellationToken).ConfigureAwait(true)).Value.ShouldNotBeNull()
            .RolledRemaining.ShouldBe(new RolledRemaining(42m, Hour));
    }

    [Fact]
    public async Task Accumulate_replaces_a_redelivered_aggregate_and_refuses_an_unidentified_history()
    {
        var handler = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions { UseSdkDelivery = true }));
        DomainSharedProjectionRebuildIdentity identity = Identity(Tenant, "rebuild-redelivery");
        DomainSharedProjectionRebuildCandidate candidate = await handler
            .CreateEmptyCandidateAsync(identity, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        candidate = await handler.AccumulateAsync(
            identity,
            candidate,
            new ProjectionRequest(Tenant, "work", ChildId, ChildHistory(Tenant)),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        candidate = await handler.AccumulateAsync(
            identity,
            candidate,
            new ProjectionRequest(Tenant, "work", ChildId, ChildHistory(Tenant)),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        candidate = await handler.AccumulateAsync(
            identity,
            candidate,
            new ProjectionRequest(Tenant, "work", ParentId, ParentHistory(Tenant)),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        using (JsonDocument document = JsonDocument.Parse(candidate.State))
        {
            document.RootElement.GetProperty("histories").GetArrayLength().ShouldBe(2);
        }

        DomainProjectionRebuildPlan plan = await handler
            .FinalizeAsync(identity, candidate, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        plan.Operations.Select(static operation => operation.Key).ShouldBeUnique();

        _ = await Should.ThrowAsync<ArgumentException>(() => handler.AccumulateAsync(
            identity,
            candidate,
            new ProjectionRequest(Tenant, "work", " ", ChildHistory(Tenant)),
            TestContext.Current.CancellationToken)).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("party", WorksReadModelKeys.RuntimeFamily)]
    [InlineData("work", WorkItemSharedProjectionRebuildHandler.ProjectionTypeName)]
    [InlineData("work", "some-other-projection")]
    [InlineData("party", "some-other-projection")]
    public async Task Every_lifecycle_step_refuses_an_identity_outside_the_works_rollup_route(string domain, string projectionType)
    {
        var handler = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions { UseSdkDelivery = true }));
        DomainSharedProjectionRebuildIdentity valid = Identity(Tenant, "rebuild-identity");
        var foreign = new DomainSharedProjectionRebuildIdentity(
            Tenant,
            domain,
            projectionType,
            valid.OperationId,
            valid.CatalogFingerprint);
        DomainSharedProjectionRebuildCandidate candidate = await handler
            .CreateEmptyCandidateAsync(valid, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        // The route guard is what keeps another domain's rebuild from being staged through the Works handler,
        // so it must hold on every entry point, not only the first one a test happens to call.
        _ = await Should.ThrowAsync<InvalidOperationException>(
            () => handler.CreateEmptyCandidateAsync(foreign, TestContext.Current.CancellationToken)).ConfigureAwait(true);
        _ = await Should.ThrowAsync<InvalidOperationException>(() => handler.AccumulateAsync(
            foreign,
            candidate,
            new ProjectionRequest(Tenant, "work", ChildId, ChildHistory(Tenant)),
            TestContext.Current.CancellationToken)).ConfigureAwait(true);
        _ = await Should.ThrowAsync<InvalidOperationException>(
            () => handler.FinalizeAsync(foreign, candidate, TestContext.Current.CancellationToken)).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("tenant-beta", "work")]
    [InlineData(Tenant, "party")]
    public async Task Accumulate_refuses_history_from_another_tenant_or_domain(string historyTenant, string historyDomain)
    {
        var handler = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions { UseSdkDelivery = true }));
        DomainSharedProjectionRebuildIdentity identity = Identity(Tenant, "rebuild-cross-tenant");
        DomainSharedProjectionRebuildCandidate candidate = await handler
            .CreateEmptyCandidateAsync(identity, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        InvalidOperationException thrown = await Should.ThrowAsync<InvalidOperationException>(() => handler.AccumulateAsync(
            identity,
            candidate,
            new ProjectionRequest(historyTenant, historyDomain, ChildId, ChildHistory(Tenant)),
            TestContext.Current.CancellationToken)).ConfigureAwait(true);

        thrown.Message.ShouldContain("outside its tenant/domain identity");
    }

    [Fact]
    public async Task Single_aggregate_projection_dispatch_is_refused_as_an_unsupported_capability()
    {
        var handler = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions { UseSdkDelivery = true }));

        // Ordinary delivery enters through the SDK epoch dispatcher; the direct single-history method
        // cannot bypass its capture, checkpoint and fencing protocol.
        DomainProjectionHandlerResult result = await handler.ProjectAsync(
            new ProjectionRequest(Tenant, "work", ParentId, ParentHistory(Tenant)),
            "dispatch-1",
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.Status.ShouldBe(ProjectionDispatchStatus.Failed);
        result.ReasonCode.ShouldBe(ProjectionDispatchReasonCodes.UnsupportedCapability);
        result.State.ShouldBeNull();
    }

    /// <summary>Refused evidence after a valid prefix never replaces the last committed tenant generation.</summary>
    /// <param name="failure">The unknown type or source position corruption.</param>
    [Theory]
    [InlineData("unknown")]
    [InlineData("duplicate")]
    [InlineData("conflicting-duplicate")]
    [InlineData("duplicate-spawn")]
    [InlineData("gap")]
    [InlineData("reordered")]
    [InlineData("foreign-type")]
    [InlineData("missing-estimate")]
    public async Task InvalidHistoryCannotPublishPartialProjection(string failure)
    {
        ProjectionEventDto[] valid = ParentHistory(Tenant);
        ProjectionEventDto[] history = failure switch
        {
            "unknown" => [valid[0], valid[1] with { EventTypeName = "FutureWorksEvent" }],
            "duplicate" => [valid[0], valid[0]],
            "conflicting-duplicate" => [valid[0], valid[1] with { SequenceNumber = 1 }],
            "duplicate-spawn" => [.. valid, ParentWithSpawnHistory(Tenant, null)[^1] with { SequenceNumber = 2 }],
            "gap" => [valid[0], valid[1] with { SequenceNumber = 3, GlobalPosition = 3 }],
            "foreign-type" => [valid[0], valid[1] with { EventTypeName = "Foreign.Namespace.WorkItemAssigned" }],
            "missing-estimate" => [.. valid, MissingEstimate()],
            _ => [valid[1], valid[0]],
        };
        await RefuseRebuildAsync(new InMemoryReadModelStore(), Tenant,
            "refused-evidence-" + failure, [(ParentId, history)],
            invalidEnvelopePositions: failure is "duplicate" or "conflicting-duplicate" or "duplicate-spawn" or "gap" or "reordered").ConfigureAwait(true);

        static ProjectionEventDto MissingEstimate()
        {
            ProjectionEventDto dto = Dto(new ReEstimated(ParentId, 3, new TenantId(Tenant), new WorkItemId(ParentId), 0m, Hour), 3);
            var json = System.Text.Json.Nodes.JsonNode.Parse(dto.Payload)!.AsObject();
            json.Remove("Estimated").ShouldBeTrue();
            return dto with { Payload = JsonSerializer.SerializeToUtf8Bytes(json) };
        }
    }

    /// <summary>An existing aggregate cannot be captured without evidence; persisted command refusals remain a valid history.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptyAggregateHistoryIsRefusedWhileRejectionOnlyHistoryIsRetained(bool nullEvents)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var handler = new WorkItemSharedProjectionRebuildHandler();
        var identity = Identity(Tenant, "empty-aggregate");
        var candidate = await handler.CreateEmptyCandidateAsync(identity, ct);
        candidate = await handler.AccumulateAsync(identity, candidate,
            new ProjectionRequest(Tenant, "work", ParentId, nullEvents ? null! : []), ct);
        (await Should.ThrowAsync<InvalidOperationException>(() => handler.FinalizeAsync(identity, candidate, ct)))
            .Message.ShouldContain("no committed evidence");

        var rejection = new Hexalith.Works.Contracts.Events.Rejections.WorkItemTransitionRejected(
            new TenantId(Tenant), new WorkItemId(ParentId), WorkItemStatus.Created, "invalid-act");
        var store = new InMemoryReadModelStore();
        await RebuildAsync(store, Tenant, "rejection-only", [(ParentId, [Dto(rejection, 1)])]);
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        var scope = handler.CreateScope(Tenant);
        var index = await ReadCurrentIndexAsync(store, Tenant);
        index.MemberWorkItemIds.ShouldBe([ParentId]);
        index.LastSequences[ParentId].ShouldBe(0);
        index.Items.ShouldBeEmpty();
        var rollUp = await coordinator.ReadAsync<WorksRuntimeDocument>(scope, WorksReadModelKeys.RuntimeRollUpKey(ParentId), ct);
        rollUp.IsAvailable.ShouldBeTrue();
        rollUp.Value.ShouldBeNull();
        (await WorkItemRuntimeHistoryStore.ReadAsync(coordinator, scope, rollUp.Generation, ParentId, ct))
            .Events.ShouldHaveSingleItem().EventTypeName.ShouldBe(rejection.GetType().Name);
        await RefuseRebuildAsync(new InMemoryReadModelStore(), Tenant, "empty-aggregate-lifecycle", [(ParentId, [])]);
    }

    [Fact]
    public async Task RejectionOnlyReplacementRetiresPreviouslyServedRollUp()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var store = new InMemoryReadModelStore();
        var tenant = new TenantId(Tenant);
        var rejection = new WorkItemTransitionRejected(tenant, new WorkItemId(ChildId), WorkItemStatus.Created, "invalid");
        ProjectionEventDto[] childHistory = [Dto(rejection, 1)];
        await RebuildAsync(store, Tenant, "spawn-supplies-child-model", [
            (ParentId, ParentWithSpawnHistory(Tenant, new WorkItemEffort(4m, Hour))), (ChildId, childHistory)]);
        (await QueryWorkItemAsync(store, Tenant, ChildId)).Estimated.ShouldBe(4m);
        (await QueryWhatsNextAsync(store, Tenant)).ShouldContain(item => item.WorkItemId.Value == ParentId);
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        var scope = new WorkItemSharedProjectionRebuildHandler().CreateScope(Tenant);
        long originalGeneration = (await coordinator.GetStatusAsync(scope, ct)).ActiveGeneration;

        // The authoritative inventory retires the spawning owner. The retained child's stream is identical.
        await RebuildAsync(store, Tenant, "retain-rejection-only-child", [(ChildId, childHistory)]);

        var reopened = new SharedProjectionEpochCoordinator(store, store);
        var rollUp = await reopened.ReadAsync<WorksRuntimeDocument>(scope, WorksReadModelKeys.RuntimeRollUpKey(ChildId), ct);
        rollUp.IsAvailable.ShouldBeTrue();
        rollUp.Generation.ShouldBeGreaterThan(originalGeneration);
        rollUp.Value.ShouldBeNull();
        var index = await ReadCurrentIndexAsync(store, Tenant);
        index.MemberWorkItemIds.ShouldBe([ChildId]);
        index.LastSequences[ChildId].ShouldBe(0);
        index.Items.ShouldBeEmpty();
        (await QueryWhatsNextAsync(store, Tenant)).ShouldBeEmpty();
        var detail = new GetWorkItemQueryHandler(CoordinatorPolicy(), reopened);
        QueryResult result = await detail.ExecuteAsync(new QueryEnvelope(Tenant, "work", ChildId,
            GetWorkItemQueryHandler.GetWorkItemQueryType, [], "corr", "user") { AuthenticatedWorkloadId = "sdk-test" }, ct);
        result.Success.ShouldBeFalse();
        result.Metadata.ShouldNotBeNull().Lifecycle.ShouldBe(ProjectionLifecycleState.Unavailable);
    }

    [Fact]
    public async Task RejectedParentChangeCannotIntroduceAnEdgeIntoTheCommittedTopology()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenant = new TenantId(Tenant);
        var proposed = new WorkItemId("other-parent");
        var rejected = new WorkItemCannotReferenceSecondParent(tenant, new WorkItemId(ChildId),
            new ParentWorkItemReference(tenant, new WorkItemId(ParentId)), new ParentWorkItemReference(tenant, proposed));
        var store = new InMemoryReadModelStore();
        await RebuildAsync(store, Tenant, "rejected-edge", [
            (ParentId, ParentHistory(Tenant)),
            (ChildId, [.. ChildHistory(Tenant), Dto(rejected, 4)]),
            (proposed.Value, [Dto(new WorkItemCreated(proposed.Value, 1, tenant, proposed, new Obligation("Other parent")), 1)])]);
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        var scope = new WorkItemSharedProjectionRebuildHandler().CreateScope(Tenant);
        var topology = (await coordinator.ReadAsync<WorksRuntimeDocument>(scope, WorksReadModelKeys.RuntimeTopologyKey, ct))
            .Value.ShouldNotBeNull().As<WorksRuntimeTopology>();
        topology.ChildrenByParent.ShouldHaveSingleItem().Key.ShouldBe(ParentId);
        topology.ChildrenByParent[ParentId].ShouldBe([ChildId]);
        (await ReadCurrentRollUpAsync(store, Tenant, proposed.Value)).ChildWorkItemIds.ShouldBeEmpty();
        (await QueryWorkItemAsync(store, Tenant, ChildId)).LatestAcceptedSourceSequence.ShouldBe(3);
    }

    /// <summary>Rejected envelopes advance retained history independently of the accepted projection watermark.</summary>
    [Fact]
    public async Task RejectionEnvelopesDoNotAdvanceAcceptedProjectionWatermarks()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenant = new TenantId(Tenant);
        var parent = new WorkItemId(ParentId);
        var leading = new Hexalith.Works.Contracts.Events.Rejections.WorkItemTransitionRejected(tenant, parent, WorkItemStatus.Created, "first");
        var trailing = new Hexalith.Works.Contracts.Events.Rejections.WorkItemTransitionRejected(tenant, parent, WorkItemStatus.Assigned, "last");
        var store = new InMemoryReadModelStore();
        await RebuildAsync(store, Tenant, "accepted-watermark", [(ParentId,
        [
            Dto(leading, 1),
            Dto(new WorkItemCreated(ParentId, 1, tenant, parent, new Obligation("Parent")), 2),
            Dto(new WorkItemAssigned(ParentId, 2, tenant, parent, Binding), 3),
            Dto(trailing, 4),
        ])]).ConfigureAwait(true);

        WorkItemRollUp rollUp = await ReadCurrentRollUpAsync(store, Tenant, ParentId).ConfigureAwait(true);
        rollUp.Status.ShouldBe(WorkItemStatus.Assigned);
        rollUp.LatestAcceptedSourceSequence.ShouldBe(3);
        WorksWhatsNextTenantIndex index = await ReadCurrentIndexAsync(store, Tenant).ConfigureAwait(true);
        index.LastSequences[ParentId].ShouldBe(3);
        index.Items[ParentId].LatestAcceptedSourceSequence.ShouldBe(3);
        (await QueryWhatsNextAsync(store, Tenant).ConfigureAwait(true)).ShouldHaveSingleItem().LatestAcceptedSourceSequence.ShouldBe(3);
        (await QueryWorkItemAsync(store, Tenant, ParentId).ConfigureAwait(true)).LatestAcceptedSourceSequence.ShouldBe(3);

        var reopened = new SharedProjectionEpochCoordinator(store, store);
        var scope = new WorkItemSharedProjectionRebuildHandler().CreateScope(Tenant);
        long generation = (await reopened.GetStatusAsync(scope, ct).ConfigureAwait(true)).ActiveGeneration;
        var retained = await WorkItemRuntimeHistoryStore.ReadAsync(reopened, scope, generation, ParentId, ct).ConfigureAwait(true);
        retained.Events.Select(ev => ev.SequenceNumber).ShouldBe([1L, 2L, 3L, 4L]);
        retained.Events[^1].EventTypeName.ShouldBe(trailing.GetType().Name);
    }

    /// <summary>
    /// Proves live replay, shared projection rebuild, GetWorkItemQueryHandler, and WhatsNextQueryHandler
    /// report identical effort and status at every position (10/7, 4/7, 10/7) of the checked-in pre-change stream.
    /// </summary>
    [Fact]
    public async Task PreChangeReEstimateOverrunFixtureAchievesLiveRebuildAndSerializedQueryParityAtEveryPosition()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string fixturePath = Path.Combine(AppContext.BaseDirectory, "MigrationFixtures", "ReEstimateOverrunPreChangeStream.v1.json");
        File.Exists(fixturePath).ShouldBeTrue($"Expected checked-in migration fixture at '{fixturePath}'.");

        using JsonDocument fixture = JsonDocument.Parse(await File.ReadAllTextAsync(fixturePath, ct).ConfigureAwait(true));
        JsonElement root = fixture.RootElement;
        string tenantId = root.GetProperty("tenantId").GetString().ShouldNotBeNull();
        string parentId = root.GetProperty("parentWorkItemId").GetString().ShouldNotBeNull();
        string childId = root.GetProperty("workItemId").GetString().ShouldNotBeNull();
        var tenant = new TenantId(tenantId);
        var parentWorkItem = new WorkItemId(parentId);
        var childWorkItem = new WorkItemId(childId);

        (ProjectionEventDto Dto, IEventPayload Payload)[] parentHistory = ParseFixtureStream(root.GetProperty("parentStream"));
        (ProjectionEventDto Dto, IEventPayload Payload)[] childHistory = ParseFixtureStream(root.GetProperty("stream"));
        childHistory.Length.ShouldBe(6);

        var ordinaryStore = new InMemoryReadModelStore();
        var ordinaryCoordinator = new SharedProjectionEpochCoordinator(ordinaryStore, ordinaryStore);
        var ordinaryHandler = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions { UseSdkDelivery = true }));
        using ServiceProvider ordinaryProvider = WorksSdkProjectionQueryTests.NamedProjectionProvider(
            ordinaryStore, ordinaryStore, ordinaryCoordinator, ordinaryHandler);
        var ordinaryIdentity = new DomainProjectionIdentityOptions { AppId = "works-overrun-delivery-test", ServiceVersion = "v1" };
        string ordinaryFingerprint = ProjectionRouteCatalogFingerprint.Compute(ordinaryIdentity.AppId, ordinaryIdentity.ServiceVersion,
            [new ProjectionDispatchRoute("work", WorksReadModelKeys.RuntimeFamily)]);
        foreach (var (dto, _) in parentHistory)
        {
            await DeliverAsync(parentId, dto).ConfigureAwait(true);
        }

        int deliveredChildEvents = 0;
        (int PrefixLength, decimal ExpectedEstimated, decimal ExpectedDone, decimal ExpectedRemaining, decimal ExpectedParentRolled)[] positions =
        [
            (4, 10m, 7m, 3m, 8m),
            (5, 4m, 7m, 0m, 5m),
            (6, 10m, 7m, 3m, 8m),
        ];

        foreach ((int prefixLength, decimal expectedEstimated, decimal expectedDone, decimal expectedRemaining, decimal expectedParentRolled) in positions)
        {
            (ProjectionEventDto Dto, IEventPayload Payload)[] childPrefix = [.. childHistory.Take(prefixLength)];

            // 1. Live aggregate replay + live projections (Roll-Up and What's Next)
            var liveChildState = new WorkItemState();
            var liveRollUp = new WorkItemRollUpProjection();
            var liveQueue = new WhatsNextQueueProjection();

            foreach ((ProjectionEventDto dto, IEventPayload payload) in parentHistory)
            {
                var delivery = new WorkItemRollUpEvent(tenant, parentWorkItem, dto.SequenceNumber, payload);
                liveRollUp.Project(delivery);
                _ = liveQueue.Project(delivery);
            }

            foreach ((ProjectionEventDto dto, IEventPayload payload) in childPrefix)
            {
                ApplyEvent(liveChildState, payload);
                var delivery = new WorkItemRollUpEvent(tenant, childWorkItem, dto.SequenceNumber, payload);
                liveRollUp.Project(delivery);
                _ = liveQueue.Project(delivery);
            }

            liveChildState.InitialEffort.ShouldBe(new WorkItemEffort(expectedEstimated, Hour, expectedDone));
            liveChildState.Remaining.ShouldBe(expectedRemaining);
            liveChildState.Status.ShouldBe(WorkItemStatus.InProgress);

            WorkItemRollUp liveChildRollUp = liveRollUp.Get(tenant, childWorkItem).ShouldNotBeNull();
            WorkItemRollUp liveParentRollUp = liveRollUp.Get(tenant, parentWorkItem).ShouldNotBeNull();
            IReadOnlyList<WhatsNextItem> liveWhatsNext = liveQueue.WhatsNext(tenant, liveRollUp.Get);

            // 2. WorkItemSharedProjectionRebuildHandler rebuild into a fresh store
            var store = new InMemoryReadModelStore();
            await RebuildAsync(
                store,
                tenantId,
                $"overrun-parity-pos-{prefixLength}",
                [
                    (parentId, [.. parentHistory.Select(static item => item.Dto)]),
                    (childId, [.. childPrefix.Select(static item => item.Dto)]),
                ]).ConfigureAwait(true);

            WorkItemRollUp rebuiltChildRollUp = await ReadCurrentRollUpAsync(store, tenantId, childId).ConfigureAwait(true);
            WorkItemRollUp rebuiltParentRollUp = await ReadCurrentRollUpAsync(store, tenantId, parentId).ConfigureAwait(true);

            // 3. Serialized GetWorkItemQueryHandler & WhatsNextQueryHandler (including Metadata)
            QueryResult childQueryResult = await ExecuteWorkItemQueryAsync(store, tenantId, childId).ConfigureAwait(true);
            AssertCurrentHealthyMetadata(childQueryResult.Metadata);
            WorkItemView childView = childQueryResult.GetPayload().Deserialize<WorkItemView>(Web).ShouldNotBeNull();

            QueryResult parentQueryResult = await ExecuteWorkItemQueryAsync(store, tenantId, parentId).ConfigureAwait(true);
            AssertCurrentHealthyMetadata(parentQueryResult.Metadata);
            WorkItemView parentView = parentQueryResult.GetPayload().Deserialize<WorkItemView>(Web).ShouldNotBeNull();

            QueryResult whatsNextQueryResult = await ExecuteWhatsNextQueryAsync(store, tenantId).ConfigureAwait(true);
            AssertCurrentHealthyMetadata(whatsNextQueryResult.Metadata);
            IReadOnlyList<WhatsNextItem> rebuiltWhatsNext = whatsNextQueryResult.GetPayload()
                .Deserialize<IReadOnlyList<WhatsNextItem>>(Web).ShouldNotBeNull();

            for (; deliveredChildEvents < prefixLength; deliveredChildEvents++)
            {
                await DeliverAsync(childId, childHistory[deliveredChildEvents].Dto).ConfigureAwait(true);
            }

            AssertOrdinaryQueryParity(await ExecuteWorkItemQueryAsync(ordinaryStore, tenantId, childId).ConfigureAwait(true), childQueryResult);
            AssertOrdinaryQueryParity(await ExecuteWorkItemQueryAsync(ordinaryStore, tenantId, parentId).ConfigureAwait(true), parentQueryResult);
            AssertOrdinaryQueryParity(await ExecuteWhatsNextQueryAsync(ordinaryStore, tenantId).ConfigureAwait(true), whatsNextQueryResult);

            // Exact parity assertions across live aggregate, live Roll-Up, rebuilt Roll-Up, GetWorkItemView, and WhatsNext
            liveChildRollUp.OwnEffort.ShouldBe(liveChildState.InitialEffort);
            liveChildRollUp.OwnRemaining.ShouldBe(new OwnRemaining(expectedRemaining, Hour));
            liveChildRollUp.Status.ShouldBe(WorkItemStatus.InProgress);

            rebuiltChildRollUp.OwnEffort.ShouldBe(liveChildState.InitialEffort);
            rebuiltChildRollUp.OwnRemaining.ShouldBe(liveChildRollUp.OwnRemaining);
            rebuiltChildRollUp.Status.ShouldBe(liveChildState.Status);
            rebuiltChildRollUp.Degraded.ShouldBeFalse();
            rebuiltChildRollUp.ProjectionDiagnostics.ShouldBeEmpty();

            childView.Found.ShouldBeTrue();
            childView.Estimated.ShouldBe(expectedEstimated);
            childView.Done.ShouldBe(expectedDone);
            childView.Remaining.ShouldBe(expectedRemaining);
            childView.Unit.ShouldBe(Hour);
            childView.Status.ShouldBe(WorkItemStatus.InProgress);
            childView.LatestAcceptedSourceSequence.ShouldBe(prefixLength);

            liveParentRollUp.RolledRemaining.ShouldBe(new RolledRemaining(expectedParentRolled, Hour));
            rebuiltParentRollUp.RolledRemaining.ShouldBe(liveParentRollUp.RolledRemaining);
            rebuiltParentRollUp.Degraded.ShouldBeFalse();
            parentView.Found.ShouldBeTrue();
            parentView.Estimated.ShouldBe(5m);
            parentView.Done.ShouldBe(0m);
            parentView.Remaining.ShouldBe(5m);
            parentView.Unit.ShouldBe(Hour);
            parentView.Status.ShouldBe(WorkItemStatus.Assigned);

            // Active InProgress overrun child stays out of WhatsNext; eligible parent matches live & rebuilt rolled remaining.
            WhatsNextItem liveParentNext = liveWhatsNext.ShouldHaveSingleItem();
            WhatsNextItem rebuiltParentNext = rebuiltWhatsNext.ShouldHaveSingleItem();
            rebuiltParentNext.WorkItemId.ShouldBe(parentWorkItem);
            rebuiltParentNext.Status.ShouldBe(liveParentNext.Status);
            rebuiltParentNext.OwnRemaining.ShouldBe(liveParentNext.OwnRemaining);
            rebuiltParentNext.RolledRemaining.ShouldBe(new RolledRemaining(expectedParentRolled, Hour));
            rebuiltParentNext.RolledRemaining.ShouldBe(liveParentNext.RolledRemaining);
            rebuiltParentNext.RolledRemainingByUnit.ShouldBe(liveParentNext.RolledRemainingByUnit);
        }

        // 4. Incremental FoldCatchUpAsync parity across 10/7 (seeded) -> ReEstimated(4) -> ReEstimated(10).
        var incrementalStore = new InMemoryReadModelStore();
        await RebuildAsync(
            incrementalStore,
            tenantId,
            "overrun-incremental-seed",
            [
                (parentId, [.. parentHistory.Select(static item => item.Dto)]),
                (childId, [.. childHistory.Take(4).Select(static item => item.Dto)]),
            ]).ConfigureAwait(true);

        var catchUpHandler = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions { UseSdkDelivery = true }));
        var catchUpCoordinator = new SharedProjectionEpochCoordinator(incrementalStore, incrementalStore);
        SharedProjectionScope scope = catchUpHandler.CreateScope(tenantId);

        (int EventIndex, decimal ExpectedEstimated, decimal ExpectedRemaining, decimal ExpectedParentRolled)[] incrementalSteps =
        [
            (4, 4m, 0m, 5m),
            (5, 10m, 3m, 8m),
        ];

        foreach ((int eventIndex, decimal expectedEstimated, decimal expectedRemaining, decimal expectedParentRolled) in incrementalSteps)
        {
            ProjectionEventDto stepDto = childHistory[eventIndex].Dto;
            SharedProjectionLease lease = await catchUpCoordinator.RefreshLeaseAsync(scope, catchUpHandler.OrdinaryWriterId, ct).ConfigureAwait(true);
            var delivery = new SharedProjectionDelivery(
                childId,
                stepDto.SequenceNumber,
                JsonSerializer.SerializeToUtf8Bytes(new ProjectionRequest(tenantId, "work", childId, [stepDto]), Web),
                JsonSerializer.SerializeToUtf8Bytes(stepDto.SequenceNumber),
                new SharedProjectionControlIndexIntent(WorksReadModelKeys.RuntimeControlIndex),
                OwnerSequenceNumber: stepDto.SequenceNumber);

            (await catchUpCoordinator.JournalAsync(scope, lease, delivery, ct).ConfigureAwait(true))
                .ShouldBe(SharedProjectionJournalResult.Journaled);
            _ = await catchUpCoordinator.CatchUpAsync(
                scope,
                (entry, generation, token) => catchUpHandler.FoldCatchUpAsync(entry, generation, catchUpCoordinator, token),
                ct).ConfigureAwait(true);

            WorkItemRollUp incrementalChild = await ReadCurrentRollUpAsync(incrementalStore, tenantId, childId).ConfigureAwait(true);
            incrementalChild.OwnEffort.ShouldBe(new WorkItemEffort(expectedEstimated, Hour, 7m));
            incrementalChild.OwnRemaining.ShouldBe(new OwnRemaining(expectedRemaining, Hour));
            incrementalChild.Status.ShouldBe(WorkItemStatus.InProgress);
            incrementalChild.Degraded.ShouldBeFalse();

            WorkItemRollUp incrementalParent = await ReadCurrentRollUpAsync(incrementalStore, tenantId, parentId).ConfigureAwait(true);
            incrementalParent.RolledRemaining.ShouldBe(new RolledRemaining(expectedParentRolled, Hour));
            incrementalParent.Degraded.ShouldBeFalse();

            QueryResult incChildQuery = await ExecuteWorkItemQueryAsync(incrementalStore, tenantId, childId).ConfigureAwait(true);
            AssertCurrentHealthyMetadata(incChildQuery.Metadata);
            WorkItemView incChildView = incChildQuery.GetPayload().Deserialize<WorkItemView>(Web).ShouldNotBeNull();
            incChildView.Found.ShouldBeTrue();
            incChildView.Estimated.ShouldBe(expectedEstimated);
            incChildView.Done.ShouldBe(7m);
            incChildView.Remaining.ShouldBe(expectedRemaining);
            incChildView.Unit.ShouldBe(Hour);
            incChildView.Status.ShouldBe(WorkItemStatus.InProgress);
            incChildView.LatestAcceptedSourceSequence.ShouldBe(stepDto.SequenceNumber);

            QueryResult incNextQuery = await ExecuteWhatsNextQueryAsync(incrementalStore, tenantId).ConfigureAwait(true);
            AssertCurrentHealthyMetadata(incNextQuery.Metadata);
            WhatsNextItem incParentNext = incNextQuery.GetPayload()
                .Deserialize<IReadOnlyList<WhatsNextItem>>(Web).ShouldNotBeNull()
                .ShouldHaveSingleItem();
            incParentNext.WorkItemId.ShouldBe(parentWorkItem);
            incParentNext.OwnRemaining.ShouldBe(new OwnRemaining(5m, Hour));
            incParentNext.RolledRemaining.ShouldBe(new RolledRemaining(expectedParentRolled, Hour));
        }

        async Task DeliverAsync(string aggregateId, ProjectionEventDto dto)
        {
            var projection = new ProjectionRequest(tenantId, "work", aggregateId, [dto]);
            var request = new ProjectionDispatchRequest(projection, [WorksReadModelKeys.RuntimeFamily],
                $"{aggregateId}-{dto.SequenceNumber}", ordinaryFingerprint);
            ProjectionDispatchResponse response = await DomainProjectionDispatcher.DispatchAsync(
                ordinaryProvider, request, new ProjectionDispatchOptions(), ordinaryIdentity, ct).ConfigureAwait(false);
            response.Outcomes.ShouldHaveSingleItem().Status.ShouldBe(ProjectionDispatchStatus.Completed);
        }

        static void AssertOrdinaryQueryParity(QueryResult ordinary, QueryResult rebuilt)
        {
            AssertCurrentHealthyMetadata(ordinary.Metadata);
            JsonElement.DeepEquals(ordinary.GetPayload(), rebuilt.GetPayload()).ShouldBeTrue();
        }
    }

    /// <summary>Historical persisted events with act notes over 1,000 chars rebuild and query cleanly without leaking note content.</summary>
    [Fact]
    public async Task HistoricalOverLimitActNotesRebuildAndQueryCleanlyWithoutLeakingNotes()
    {
        const string progressSentinel = "HISTORICAL-PROGRESS-NOTE-SENTINEL";
        const string reEstimateSentinel = "HISTORICAL-REESTIMATE-NOTE-SENTINEL";
        const string rescheduleSentinel = "HISTORICAL-RESCHEDULE-NOTE-SENTINEL";
        const string assignedReEstimateSentinel = "HISTORICAL-ASSIGNED-REESTIMATE-SENTINEL";
        const string assignedRescheduleSentinel = "HISTORICAL-ASSIGNED-RESCHEDULE-SENTINEL";

        string longProgressNote = progressSentinel + new string('p', WorkItemActNotePolicy.MaxLength + 200);
        string longReEstimateNote = reEstimateSentinel + new string('r', WorkItemActNotePolicy.MaxLength + 250);
        string longRescheduleNote = rescheduleSentinel + new string('s', WorkItemActNotePolicy.MaxLength + 300);
        string longAssignedReEstimateNote = assignedReEstimateSentinel + new string('a', WorkItemActNotePolicy.MaxLength + 220);
        string longAssignedRescheduleNote = assignedRescheduleSentinel + new string('b', WorkItemActNotePolicy.MaxLength + 240);

        var tenant = new TenantId(Tenant);
        var inProgressItem = new WorkItemId(ParentId);
        var eligibleAssignedItem = new WorkItemId(ChildId);

        ProjectionEventDto[] inProgressHistory =
        [
            Dto(new WorkItemCreated(ParentId, 1, tenant, inProgressItem, new Obligation("Historical long notes rebuild"), new WorkItemEffort(10m, Hour)), 1),
            Dto(new WorkItemAssigned(ParentId, 2, tenant, inProgressItem, Binding), 2),
            Dto(new WorkItemClaimed(ParentId, 3, tenant, inProgressItem, Binding), 3),
            Dto(new ProgressReported(ParentId, 4, tenant, inProgressItem, 7m, Hour, longProgressNote), 4),
            Dto(new ReEstimated(ParentId, 5, tenant, inProgressItem, 4m, Hour, longReEstimateNote), 5),
            Dto(new WorkItemRescheduled(ParentId, 6, tenant, inProgressItem, new WorkItemSchedule(Priority.High, new DateOnly(2026, 9, 1)), longRescheduleNote), 6),
        ];

        ProjectionEventDto[] eligibleAssignedHistory =
        [
            Dto(new WorkItemCreated(ChildId, 1, tenant, eligibleAssignedItem, new Obligation("Eligible assigned item with historical long notes"), new WorkItemEffort(6m, Hour)), 1),
            Dto(new WorkItemAssigned(ChildId, 2, tenant, eligibleAssignedItem, Binding), 2),
            Dto(new ReEstimated(ChildId, 3, tenant, eligibleAssignedItem, 9m, Hour, longAssignedReEstimateNote), 3),
            Dto(new WorkItemRescheduled(ChildId, 4, tenant, eligibleAssignedItem, new WorkItemSchedule(Priority.Critical, new DateOnly(2026, 8, 15)), longAssignedRescheduleNote), 4),
        ];

        var store = new InMemoryReadModelStore();
        await RebuildAsync(
            store,
            Tenant,
            "historical-long-notes",
            [(ParentId, inProgressHistory), (ChildId, eligibleAssignedHistory)]).ConfigureAwait(true);

        WorkItemRollUp rollUp = await ReadCurrentRollUpAsync(store, Tenant, ParentId).ConfigureAwait(true);
        rollUp.OwnEffort.ShouldBe(new WorkItemEffort(4m, Hour, 7m));
        rollUp.OwnRemaining.ShouldBe(new OwnRemaining(0m, Hour));
        rollUp.Status.ShouldBe(WorkItemStatus.InProgress);
        rollUp.Degraded.ShouldBeFalse();
        rollUp.ProjectionDiagnostics.ShouldBeEmpty();

        string[] allSentinels =
        [
            progressSentinel,
            reEstimateSentinel,
            rescheduleSentinel,
            assignedReEstimateSentinel,
            assignedRescheduleSentinel,
        ];

        QueryResult inProgressQuery = await ExecuteWorkItemQueryAsync(store, Tenant, ParentId).ConfigureAwait(true);
        AssertCurrentHealthyMetadata(inProgressQuery.Metadata);
        string rawInProgressJson = inProgressQuery.GetPayload().GetRawText();
        foreach (string sentinel in allSentinels)
        {
            rawInProgressJson.ShouldNotContain(sentinel, Case.Insensitive);
        }

        WorkItemView view = inProgressQuery.GetPayload().Deserialize<WorkItemView>(Web).ShouldNotBeNull();
        view.Found.ShouldBeTrue();
        view.Estimated.ShouldBe(4m);
        view.Done.ShouldBe(7m);
        view.Remaining.ShouldBe(0m);
        view.Unit.ShouldBe(Hour);
        view.Status.ShouldBe(WorkItemStatus.InProgress);
        view.LatestAcceptedSourceSequence.ShouldBe(6);

        // Non-empty WhatsNextQueryHandler payload proves eligible items carrying historical >1,000-char notes
        // serialize cleanly and never leak note content into queue query responses.
        QueryResult whatsNextQuery = await ExecuteWhatsNextQueryAsync(store, Tenant).ConfigureAwait(true);
        AssertCurrentHealthyMetadata(whatsNextQuery.Metadata);
        string rawWhatsNextJson = whatsNextQuery.GetPayload().GetRawText();
        foreach (string sentinel in allSentinels)
        {
            rawWhatsNextJson.ShouldNotContain(sentinel, Case.Insensitive);
        }

        WhatsNextItem nextItem = whatsNextQuery.GetPayload()
            .Deserialize<IReadOnlyList<WhatsNextItem>>(Web).ShouldNotBeNull()
            .ShouldHaveSingleItem();
        nextItem.WorkItemId.ShouldBe(eligibleAssignedItem);
        nextItem.Status.ShouldBe(WorkItemStatus.Assigned);
        nextItem.Priority.ShouldBe(Priority.Critical);
        nextItem.DueDate.ShouldBe(new DateOnly(2026, 8, 15));
        nextItem.OwnRemaining.ShouldBe(new OwnRemaining(9m, Hour));
        nextItem.LatestAcceptedSourceSequence.ShouldBe(4);
    }

    /// <summary>Rebuilds or catches up historical oversized obligations while keeping their descriptions out of query payloads.</summary>
    [Theory]
    [InlineData("pascalCaseStream", false, false)]
    [InlineData("pascalCaseStream", true, false)]
    [InlineData("camelCaseStream", false, false)]
    [InlineData("camelCaseStream", true, false)]
    [InlineData("pascalCaseStream", false, true)]
    [InlineData("camelCaseStream", true, true)]
    public async Task HistoricalOversizedObligationsRebuildAndQueryWithoutExposingDescriptions(
        string streamPropertyName, bool fullTypeNames, bool catchUp)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string fixturePath = Path.Combine(AppContext.BaseDirectory, "MigrationFixtures", "OversizedObligationPreChangeStream.v1.json");
        using JsonDocument fixture = JsonDocument.Parse(await File.ReadAllTextAsync(fixturePath, ct).ConfigureAwait(true));
        JsonElement root = fixture.RootElement;
        var tenant = new TenantId(root.GetProperty("tenantId").GetString().ShouldNotBeNull());
        var parent = new WorkItemId(root.GetProperty("workItemId").GetString().ShouldNotBeNull());
        var child = new WorkItemId(root.GetProperty("childWorkItemId").GetString().ShouldNotBeNull());
        var history = ParseFixtureStream(root.GetProperty(streamPropertyName));
        WorkItemCreated created = history[0].Payload.ShouldBeOfType<WorkItemCreated>();
        ChildSpawned spawned = history[1].Payload.ShouldBeOfType<ChildSpawned>();
        WorkItemObligationPolicy.ExceedsMaxLength(created.Obligation.Description).ShouldBeTrue();
        WorkItemObligationPolicy.ExceedsMaxLength(spawned.Obligation.Description).ShouldBeTrue();

        var store = new InMemoryReadModelStore();
        ProjectionEventDto[] events =
        [
            .. history.Select(entry => fullTypeNames
                ? entry.Dto with { EventTypeName = entry.Payload.GetType().FullName! }
                : entry.Dto),
            Dto(new WorkItemAssigned(parent.Value, 3, tenant, parent, Binding), 3),
        ];
        var parentReference = new ParentWorkItemReference(tenant, parent);
        var childCreated = new WorkItemCreated(child.Value, 1, tenant, child, spawned.Obligation, Parent: parentReference);
        ProjectionEventDto childEvent = Dto(childCreated, 1) with
        {
            GlobalPosition = 4,
            EventTypeName = fullTypeNames ? typeof(WorkItemCreated).FullName! : nameof(WorkItemCreated),
        };
        ProjectionEventDto childAssigned = Dto(new WorkItemAssigned(child.Value, 2, tenant, child, Binding), 2) with
        {
            GlobalPosition = 5,
            EventTypeName = fullTypeNames ? typeof(WorkItemAssigned).FullName! : nameof(WorkItemAssigned),
        };
        var handler = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions { UseSdkDelivery = true }));
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        SharedProjectionScope scope = handler.CreateScope(tenant.Value);
        if (catchUp)
        {
            await RebuildAsync(store, tenant.Value, "historical-oversized-obligations-seed",
                [(parent.Value, [events[0]])]).ConfigureAwait(true);
            foreach (var (owner, dto) in new (WorkItemId Owner, ProjectionEventDto Dto)[]
            {
                (parent, events[1]), (parent, events[2]), (child, childEvent), (child, childAssigned),
            })
            {
                SharedProjectionLease lease = await coordinator.RefreshLeaseAsync(scope, handler.OrdinaryWriterId, ct).ConfigureAwait(true);
                var delivery = new SharedProjectionDelivery(owner.Value, dto.GlobalPosition,
                    JsonSerializer.SerializeToUtf8Bytes(new ProjectionRequest(tenant.Value, "work", owner.Value, [dto]), Web),
                    JsonSerializer.SerializeToUtf8Bytes(dto.SequenceNumber),
                    new SharedProjectionControlIndexIntent(WorksReadModelKeys.RuntimeControlIndex),
                    OwnerSequenceNumber: dto.SequenceNumber);
                (await coordinator.JournalAsync(scope, lease, delivery, ct).ConfigureAwait(true))
                    .ShouldBe(SharedProjectionJournalResult.Journaled);
                _ = await coordinator.CatchUpAsync(scope,
                    (entry, generation, token) => handler.FoldCatchUpAsync(entry, generation, coordinator, token),
                    ct).ConfigureAwait(true);
            }
        }
        else
        {
            await RebuildAsync(store, tenant.Value, "historical-oversized-obligations",
                [(parent.Value, events), (child.Value, [childEvent, childAssigned])]).ConfigureAwait(true);
        }

        WorkItemRollUp parentRollUp = await ReadCurrentRollUpAsync(store, tenant.Value, parent.Value).ConfigureAwait(true);
        parentRollUp.ChildWorkItemIds.ShouldBe([child]);
        parentRollUp.Status.ShouldBe(WorkItemStatus.Assigned);
        parentRollUp.LatestAcceptedSourceSequence.ShouldBe(3);
        parentRollUp.Degraded.ShouldBeFalse();
        parentRollUp.ProjectionDiagnostics.ShouldBeEmpty();

        WorkItemRollUp childRollUp = await ReadCurrentRollUpAsync(store, tenant.Value, child.Value).ConfigureAwait(true);
        childRollUp.Parent.ShouldBe(parentReference);
        childRollUp.Status.ShouldBe(WorkItemStatus.Assigned);
        childRollUp.LatestAcceptedSourceSequence.ShouldBe(2);
        childRollUp.Degraded.ShouldBeFalse();
        childRollUp.ProjectionDiagnostics.ShouldBeEmpty();

        QueryResult parentQuery = await ExecuteWorkItemQueryAsync(store, tenant.Value, parent.Value).ConfigureAwait(true);
        AssertCurrentHealthyMetadata(parentQuery.Metadata);
        WorkItemView parentView = parentQuery.GetPayload().Deserialize<WorkItemView>(Web).ShouldNotBeNull();
        parentView.Found.ShouldBeTrue();
        parentView.WorkItemId.ShouldBe(parent);
        parentView.Status.ShouldBe(WorkItemStatus.Assigned);
        parentView.LatestAcceptedSourceSequence.ShouldBe(3);

        QueryResult childQuery = await ExecuteWorkItemQueryAsync(store, tenant.Value, child.Value).ConfigureAwait(true);
        AssertCurrentHealthyMetadata(childQuery.Metadata);
        WorkItemView childView = childQuery.GetPayload().Deserialize<WorkItemView>(Web).ShouldNotBeNull();
        childView.Found.ShouldBeTrue();
        childView.WorkItemId.ShouldBe(child);
        childView.Parent.ShouldBe(parentReference);
        childView.Status.ShouldBe(WorkItemStatus.Assigned);
        childView.LatestAcceptedSourceSequence.ShouldBe(2);

        QueryResult queueQuery = await ExecuteWhatsNextQueryAsync(store, tenant.Value).ConfigureAwait(true);
        AssertCurrentHealthyMetadata(queueQuery.Metadata);
        IReadOnlyList<WhatsNextItem> queue = queueQuery.GetPayload().Deserialize<IReadOnlyList<WhatsNextItem>>(Web).ShouldNotBeNull();
        queue.Select(item => item.WorkItemId).ShouldBe([parent, child], ignoreOrder: true);
        queue.ShouldAllBe(item => item.Status == WorkItemStatus.Assigned);
        queue.Single(item => item.WorkItemId == parent).LatestAcceptedSourceSequence.ShouldBe(3);
        queue.Single(item => item.WorkItemId == child).LatestAcceptedSourceSequence.ShouldBe(2);

        string[] descriptions = [created.Obligation.Description, spawned.Obligation.Description];
        string[] sentinels = ["Historical pre-change", .. descriptions.Select(description => description[^128..])];
        string[] encodedDescriptions = [.. descriptions.Select(description => Convert.ToBase64String(Encoding.UTF8.GetBytes(description)))];
        foreach (QueryResult result in new[] { parentQuery, childQuery, queueQuery })
        {
            AssertNoDescription(result.GetPayload().GetRawText());
        }

        SharedProjectionEpochStatus status = await coordinator.GetStatusAsync(scope, ct).ConfigureAwait(true);
        status.PendingDeliveryCount.ShouldBe(0);
        WorksRuntimeDocument queueRoot = await ReadModelAsync(WorksReadModelKeys.RuntimeQueueKey).ConfigureAwait(true);
        WorksRuntimeDocument pendingDateRoot = await ReadModelAsync(WorksReadModelKeys.RuntimePendingDateKey).ConfigureAwait(true);
        AssertNoDescription(queueRoot.Value.GetRawText());
        AssertNoDescription(pendingDateRoot.Value.GetRawText());

        IReadOnlyList<string> shardKeys = WorksRuntimeIndexShards.ShardKeys(queueRoot, pendingDateRoot);
        shardKeys.ShouldNotBeEmpty("The oversized-history query must also exercise persisted sharded queue models.");
        string[] queryFacingKeys =
        [
            WorksReadModelKeys.RuntimeRollUpKey(parent.Value),
            WorksReadModelKeys.RuntimeRollUpKey(child.Value),
            WorksReadModelKeys.RuntimeTopologyKey,
            .. shardKeys,
        ];
        foreach (string key in queryFacingKeys)
        {
            WorksRuntimeDocument document = await ReadModelAsync(key).ConfigureAwait(true);
            AssertNoDescription(document.Value.GetRawText());
        }

        // History pages are internal source context, not query models. Decode their retained bytes
        // through the production reader and prove the oversized events were kept, not stripped.
        WorkItemSharedRebuildAggregateHistory retained = await WorkItemRuntimeHistoryStore.ReadAsync(
            coordinator, scope, status.ActiveGeneration, parent.Value, ct).ConfigureAwait(true);
        retained.Events[0].Payload.ShouldBe(events[0].Payload);
        retained.Events[1].Payload.ShouldBe(events[1].Payload);
        WorkItemSharedRebuildAggregateHistory retainedChild = await WorkItemRuntimeHistoryStore.ReadAsync(
            coordinator, scope, status.ActiveGeneration, child.Value, ct).ConfigureAwait(true);
        retainedChild.Events.Length.ShouldBe(2);
        retainedChild.Events[0].Payload.ShouldBe(childEvent.Payload);
        retainedChild.Events[1].Payload.ShouldBe(childAssigned.Payload);
        WorksRuntimeDocument cachePage = (await coordinator.ReadGenerationAsync<WorksRuntimeDocument>(scope,
            status.ActiveGeneration, WorksReadModelKeys.RuntimeHistoryPageKey(parent.Value, 0), ct).ConfigureAwait(true)).Value.ShouldNotBeNull();
        cachePage.As<WorksRuntimeHistoryPage>().Data.ShouldNotBeEmpty();

        async Task<WorksRuntimeDocument> ReadModelAsync(string key)
            => (await coordinator.ReadGenerationAsync<WorksRuntimeDocument>(
                scope, status.ActiveGeneration, key, ct).ConfigureAwait(true)).Value.ShouldNotBeNull();

        void AssertNoDescription(string body)
        {
            foreach (string sentinel in sentinels)
            {
                body.ShouldNotContain(sentinel, Case.Insensitive);
            }

            foreach (string encoded in encodedDescriptions)
            {
                body.ShouldNotContain(encoded, Case.Sensitive);
            }

            body.ShouldNotContain("\"obligation\"", Case.Insensitive);
            body.ShouldNotContain("\"description\"", Case.Insensitive);
        }
    }

    private static void AssertCurrentHealthyMetadata(QueryResponseMetadata? metadata)
    {
        QueryResponseMetadata actual = metadata.ShouldNotBeNull();
        actual.Lifecycle.ShouldBe(ProjectionLifecycleState.Current);
        actual.IsDegraded.ShouldBe(false);
        actual.WarningCodes.ShouldBeNull();
    }

    private static async Task<QueryResult> ExecuteWorkItemQueryAsync(
        IReadModelStore store,
        string tenantId,
        string aggregateId)
    {
        var handler = new GetWorkItemQueryHandler(
            policy: CoordinatorPolicy(),
            coordinator: new SharedProjectionEpochCoordinator(store, (IReadModelBatchStore)store));
        QueryResult result = await handler.ExecuteAsync(
            new QueryEnvelope(tenantId, "work", aggregateId, GetWorkItemQueryHandler.GetWorkItemQueryType, [], "corr-1", "user-1")
            {
                AuthenticatedWorkloadId = "sdk-test",
            },
            TestContext.Current.CancellationToken).ConfigureAwait(false);
        result.Success.ShouldBeTrue();
        return result;
    }

    private static async Task<QueryResult> ExecuteWhatsNextQueryAsync(
        IReadModelStore store,
        string tenantId)
    {
        var handler = new WhatsNextQueryHandler(
            policy: CoordinatorPolicy(),
            coordinator: new SharedProjectionEpochCoordinator(store, (IReadModelBatchStore)store));
        QueryResult result = await handler.ExecuteAsync(
            new QueryEnvelope(tenantId, "work", ParentId, WhatsNextQueryHandler.WhatsNextQueryType, [], "corr-1", "user-1")
            {
                AuthenticatedWorkloadId = "sdk-test",
            },
            TestContext.Current.CancellationToken).ConfigureAwait(false);
        result.Success.ShouldBeTrue();
        return result;
    }

    private static (ProjectionEventDto Dto, IEventPayload Payload)[] ParseFixtureStream(JsonElement streamArray)
    {
        List<(ProjectionEventDto, IEventPayload)> result = [];
        foreach (JsonElement entry in streamArray.EnumerateArray())
        {
            long sequence = entry.GetProperty("sequenceNumber").GetInt64();
            string eventTypeName = entry.GetProperty("eventTypeName").GetString().ShouldNotBeNull();
            byte[] payloadBytes = JsonSerializer.SerializeToUtf8Bytes(entry.GetProperty("payload"));
            IEventPayload payload = DeserializeWorksEvent(eventTypeName, payloadBytes);
            var dto = new ProjectionEventDto(
                eventTypeName,
                payloadBytes,
                "json",
                sequence,
                DateTimeOffset.UnixEpoch.AddMinutes(sequence),
                "corr-migration")
            {
                GlobalPosition = sequence,
            };
            result.Add((dto, payload));
        }

        return [.. result];
    }

    private static IEventPayload DeserializeWorksEvent(string eventTypeName, byte[] payloadBytes)
    {
        Type eventType = eventTypeName switch
        {
            nameof(WorkItemCreated) => typeof(WorkItemCreated),
            nameof(ChildSpawned) => typeof(ChildSpawned),
            nameof(WorkItemAssigned) => typeof(WorkItemAssigned),
            nameof(WorkItemClaimed) => typeof(WorkItemClaimed),
            nameof(ProgressReported) => typeof(ProgressReported),
            nameof(ReEstimated) => typeof(ReEstimated),
            nameof(WorkItemRescheduled) => typeof(WorkItemRescheduled),
            _ => throw new ArgumentOutOfRangeException(nameof(eventTypeName), eventTypeName, "Unsupported migration fixture event type."),
        };
        return (IEventPayload)JsonSerializer.Deserialize(payloadBytes, eventType, EventStorePayloadSerialization.Options).ShouldNotBeNull();
    }

    private static void ApplyEvent(WorkItemState state, IEventPayload payload)
    {
        switch (payload)
        {
            case WorkItemCreated e: state.Apply(e); break;
            case WorkItemAssigned e: state.Apply(e); break;
            case WorkItemClaimed e: state.Apply(e); break;
            case ProgressReported e: state.Apply(e); break;
            case ReEstimated e: state.Apply(e); break;
            case WorkItemRescheduled e: state.Apply(e); break;
            default: throw new ArgumentOutOfRangeException(nameof(payload), payload.GetType().Name, "Unsupported migration fixture event.");
        }
    }

    private static DomainSharedProjectionRebuildRequest Accumulate(
        DomainSharedProjectionRebuildIdentity identity,
        long ordinal,
        string aggregateId,
        ProjectionEventDto[] events)
        => new(
            DomainSharedProjectionRebuildProtocol.Version,
            DomainSharedProjectionRebuildAction.Accumulate,
            identity,
            ordinal,
            aggregateId,
            Events: events);

    private static DomainSharedProjectionRebuildRequest Begin(DomainSharedProjectionRebuildIdentity identity,
        IReadOnlyList<(string AggregateId, ProjectionEventDto[] Events)> histories)
    {
        string fingerprint = DomainSharedProjectionRebuildFingerprint.EmptyInventory;
        long ordinal = 0;
        foreach (var history in histories.OrderBy(item => item.AggregateId, StringComparer.Ordinal))
            fingerprint = DomainSharedProjectionRebuildFingerprint.AppendInventory(fingerprint, ordinal++,
                DomainSharedProjectionRebuildFingerprint.ComputeHistory(history.AggregateId, false, history.Events));
        return Lifecycle(identity, DomainSharedProjectionRebuildAction.Begin) with
        {
            CaptureInventoryFingerprint = fingerprint,
            SourceHighWatermarks = histories.ToDictionary(item => item.AggregateId,
                item => item.Events.LastOrDefault()?.GlobalPosition ?? 0, StringComparer.Ordinal),
        };
    }

    private static ServiceProvider BuildProvider(
        InMemoryReadModelStore store,
        WorkItemSharedProjectionRebuildHandler handler)
    {
        var services = new ServiceCollection();
        _ = services.AddSingleton<IReadModelStore>(store);
        _ = services.AddSingleton<IReadModelBatchStore>(store);
        _ = services.AddSingleton<IReadModelBatchStagingStore>(store);
        _ = services.AddSingleton(new SharedProjectionEpochCoordinator(store, store));
        _ = services.AddScoped<IAsyncDomainProjectionHandler>(_ => handler);
        return services.BuildServiceProvider();
    }

    private static ProjectionEventDto[] ChildHistory(string tenantId)
    {
        var tenant = new TenantId(tenantId);
        var child = new WorkItemId(ChildId);
        var parent = new ParentWorkItemReference(tenant, new WorkItemId(ParentId));
        return
        [
            Dto(new WorkItemCreated(ChildId, 1, tenant, child, new Obligation("Child"), new WorkItemEffort(4m, Hour), Parent: parent), 1),
            Dto(new WorkItemAssigned(ChildId, 2, tenant, child, Binding), 2),
            Dto(new ProgressReported(ChildId, 3, tenant, child, 1m, Hour), 3),
        ];
    }

    private static async Task<DomainSharedProjectionRebuildResponse> DispatchAsync(
        IServiceProvider provider,
        DomainSharedProjectionRebuildRequest request)
    {
        if (request.Action == DomainSharedProjectionRebuildAction.Begin)
            _ = await provider.GetRequiredService<SharedProjectionEpochCoordinator>().RegisterWriterAsync(
                new WorkItemSharedProjectionRebuildHandler().CreateScope(request.Identity.TenantId),
                "works-runtime-v3-writer", TestContext.Current.CancellationToken).ConfigureAwait(false);
        return await DomainSharedProjectionRebuildDispatcher.DispatchAsync(
            provider,
            request,
            new ProjectionDispatchOptions(),
            new DomainProjectionIdentityOptions { AppId = "works-test", ServiceVersion = "v1" },
            TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    private static ProjectionEventDto Dto(IEventPayload payload, long sequence)
        => new(
            payload.GetType().Name,
            JsonSerializer.SerializeToUtf8Bytes(payload, payload.GetType()),
            "json",
            sequence,
            DateTimeOffset.UnixEpoch,
            "corr-1")
        { GlobalPosition = sequence };

    private static DomainSharedProjectionRebuildRequest Finalize(
        DomainSharedProjectionRebuildIdentity identity,
        DomainSharedProjectionRebuildResponse response)
        => new(
            DomainSharedProjectionRebuildProtocol.Version,
            DomainSharedProjectionRebuildAction.Finalize,
            identity,
            ExpectedAggregateCount: response.AcceptedAggregateCount,
            ExpectedInventoryFingerprint: response.InventoryFingerprint);

    private static DomainSharedProjectionRebuildIdentity Identity(string tenantId, string operationId)
    {
        // Bind rebuild admission to the SDK's advertised ordinary writer and shared family.
        string fingerprint = AdminOperationalIndexMetadata.Create(new DiscoveryResult([], []), ["work"], [],
            [new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions { UseSdkDelivery = true }))], "works-test", "v1", new ProjectionDispatchOptions(), ["work"])
            .CatalogFingerprint!;
        return new DomainSharedProjectionRebuildIdentity(
            tenantId,
            "work",
            WorksReadModelKeys.RuntimeFamily,
            operationId,
            fingerprint);
    }

    private static DomainSharedProjectionRebuildRequest Lifecycle(
        DomainSharedProjectionRebuildIdentity identity,
        DomainSharedProjectionRebuildAction action)
        => new(DomainSharedProjectionRebuildProtocol.Version, action, identity);

    private static ProjectionEventDto[] ParentHistory(string tenantId, decimal estimate = 10m)
    {
        var tenant = new TenantId(tenantId);
        var parent = new WorkItemId(ParentId);
        return
        [
            Dto(new WorkItemCreated(ParentId, 1, tenant, parent, new Obligation("Parent"), new WorkItemEffort(estimate, Hour)), 1),
            Dto(new WorkItemAssigned(ParentId, 2, tenant, parent, Binding), 2),
        ];
    }

    private static ProjectionEventDto[] ParentWithSpawnHistory(string tenantId, WorkItemEffort? spawnEffort)
    {
        var tenant = new TenantId(tenantId);
        var parent = new WorkItemId(ParentId);
        return
        [
            Dto(new WorkItemCreated(ParentId, 1, tenant, parent, new Obligation("Parent"), new WorkItemEffort(10m, Hour)), 1),
            Dto(new WorkItemAssigned(ParentId, 2, tenant, parent, Binding), 2),
            Dto(new ChildSpawned(ParentId, 3, tenant, parent, new WorkItemId(ChildId), new Obligation("Child"), spawnEffort), 3),
        ];
    }

    private static async Task<IReadOnlyList<WhatsNextItem>> QueryWhatsNextAsync(
        IReadModelStore store,
        string tenantId)
    {
        var handler = new WhatsNextQueryHandler(policy: CoordinatorPolicy(),
            coordinator: new SharedProjectionEpochCoordinator(store, (IReadModelBatchStore)store));
        QueryResult result = await handler.ExecuteAsync(
            new QueryEnvelope(tenantId, "work", ParentId, WhatsNextQueryHandler.WhatsNextQueryType, [], "corr-1", "user-1") { AuthenticatedWorkloadId = "sdk-test" },
            TestContext.Current.CancellationToken).ConfigureAwait(false);
        return result.GetPayload().Deserialize<IReadOnlyList<WhatsNextItem>>(Web).ShouldNotBeNull();
    }

    private static async Task<WorkItemView> QueryWorkItemAsync(
        IReadModelStore store,
        string tenantId,
        string aggregateId)
        => (await QueryWorkItemPayloadAsync(store, tenantId, aggregateId).ConfigureAwait(false))
            .Deserialize<WorkItemView>(Web).ShouldNotBeNull();

    private static async Task<JsonElement> QueryWorkItemPayloadAsync(
        IReadModelStore store,
        string tenantId,
        string aggregateId)
    {
        var handler = new GetWorkItemQueryHandler(policy: CoordinatorPolicy(),
            coordinator: new SharedProjectionEpochCoordinator(store, (IReadModelBatchStore)store));
        QueryResult result = await handler.ExecuteAsync(
            new QueryEnvelope(tenantId, "work", aggregateId, GetWorkItemQueryHandler.GetWorkItemQueryType, [], "corr-1", "user-1") { AuthenticatedWorkloadId = "sdk-test" },
            TestContext.Current.CancellationToken).ConfigureAwait(false);
        return result.GetPayload();
    }

    private static async Task<WorksWhatsNextTenantIndex> ReadCurrentIndexAsync(
        IReadModelStore store,
        string tenantId)
        => (await WorksRuntimeIndexReader.ReadAsync(new SharedProjectionEpochCoordinator(store, (IReadModelBatchStore)store),
            new WorkItemSharedProjectionRebuildHandler().CreateScope(tenantId),
            TestContext.Current.CancellationToken).ConfigureAwait(false)).Value.ShouldNotBeNull().Indexes.Queue;

    private static async Task<WorkItemRollUp> ReadCurrentRollUpAsync(
        IReadModelStore store,
        string tenantId,
        string aggregateId)
        => (await new SharedProjectionEpochCoordinator(store, (IReadModelBatchStore)store).ReadAsync<WorksRuntimeDocument>(
            new WorkItemSharedProjectionRebuildHandler().CreateScope(tenantId), WorksReadModelKeys.RuntimeRollUpKey(aggregateId),
            TestContext.Current.CancellationToken).ConfigureAwait(false)).Value.ShouldNotBeNull().As<WorkItemRollUp>();

    private static WorksQueryPolicy CoordinatorPolicy()
        => new(NSubstitute.Substitute.For<Hexalith.Parties.Client.Abstractions.IPartiesIdentityClient>(),
            Options.Create(new WorksQueryOptions { PermittedCoordinatorWorkloads = ["sdk-test"] }));

    private static async Task RebuildAsync(
        InMemoryReadModelStore store,
        string tenantId,
        string operationId,
        IReadOnlyList<(string AggregateId, ProjectionEventDto[] Events)> histories)
    {
        var handler = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions { UseSdkDelivery = true }));
        using ServiceProvider provider = BuildProvider(store, handler);
        DomainSharedProjectionRebuildIdentity identity = Identity(tenantId, operationId);
        DomainSharedProjectionRebuildResponse current = await DispatchAsync(provider, Begin(identity, histories)).ConfigureAwait(false);
        long ordinal = 0;
        foreach ((string aggregateId, ProjectionEventDto[] events) in histories.OrderBy(static history => history.AggregateId, StringComparer.Ordinal))
        {
            current = await DispatchAsync(provider, Accumulate(identity, ordinal, aggregateId, events)).ConfigureAwait(false);
            ordinal++;
        }

        current = await DispatchAsync(provider, Finalize(identity, current)).ConfigureAwait(false);
        _ = await DispatchAsync(provider, Lifecycle(identity, DomainSharedProjectionRebuildAction.Stage)).ConfigureAwait(false);
        current = await DispatchAsync(provider, Lifecycle(identity, DomainSharedProjectionRebuildAction.Commit)).ConfigureAwait(false);
        current.Phase.ShouldBe(DomainSharedProjectionRebuildPhase.Committed);
    }

    /// <summary>
    /// Seeds a committed SDK generation, then drives a refused capture through the SDK rebuild dispatcher and proves
    /// that malformed envelope positions fail admission, or undecodable payloads fail finalization, while readers
    /// keep the last committed generation.
    /// </summary>
    private static async Task RefuseRebuildAsync(InMemoryReadModelStore store, string tenant, string operation,
        IReadOnlyList<(string AggregateId, ProjectionEventDto[] Events)> histories, bool invalidEnvelopePositions = false)
    {
        const string seededId = "seeded-committed";
        var seededItem = new WorkItemId(seededId);
        await RebuildAsync(store, tenant, operation + "-seed", [(seededId,
        [
            Dto(new WorkItemCreated(seededId, 1, new TenantId(tenant), seededItem, new Obligation("Seeded"), new WorkItemEffort(21m, Hour)), 1),
            Dto(new WorkItemAssigned(seededId, 2, new TenantId(tenant), seededItem, Binding), 2),
        ])]).ConfigureAwait(false);

        var handler = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions { UseSdkDelivery = true }));
        using ServiceProvider provider = BuildProvider(store, handler);
        SharedProjectionEpochCoordinator coordinator = provider.GetRequiredService<SharedProjectionEpochCoordinator>();
        SharedProjectionScope scope = handler.CreateScope(tenant);
        string[] served = [WorksReadModelKeys.RuntimeRollUpKey(seededId), WorksReadModelKeys.RuntimeTopologyKey,
            WorksReadModelKeys.RuntimeHistoryKey(seededId), WorksReadModelKeys.RuntimeParkingKey(seededId)];
        var before = await WorksRuntimeIndexReader.ReadAsync(coordinator, scope, TestContext.Current.CancellationToken, served).ConfigureAwait(false);
        before.IsAvailable.ShouldBeTrue();
        byte[] historyBefore = WorkItemRuntimeHistoryStore.Serialize(await WorkItemRuntimeHistoryStore.ReadAsync(
            coordinator, scope, before.Generation, seededId, TestContext.Current.CancellationToken).ConfigureAwait(false));
        long committedGeneration = (await coordinator.GetStatusAsync(scope, TestContext.Current.CancellationToken)
            .ConfigureAwait(false)).ActiveGeneration;
        committedGeneration.ShouldBeGreaterThan(0);

        DomainSharedProjectionRebuildIdentity identity = Identity(tenant, operation);
        DomainSharedProjectionRebuildResponse current = await DispatchAsync(provider, Begin(identity, histories)).ConfigureAwait(false);
        long ordinal = 0;
        foreach ((string aggregateId, ProjectionEventDto[] events) in histories.OrderBy(static history => history.AggregateId, StringComparer.Ordinal))
        {
            if (invalidEnvelopePositions)
            {
                Exception exception = await Should.ThrowAsync<Exception>(() =>
                    DispatchAsync(provider, Accumulate(identity, ordinal, aggregateId, events))).ConfigureAwait(false);
                exception.GetType().FullName.ShouldBe("Hexalith.EventStore.DomainService.ProjectionDispatchValidationException");
                exception.Message.ShouldBe(ProjectionDispatchReasonCodes.MalformedOutcome);
                DomainSharedProjectionRebuildResponse inspection = await DispatchAsync(provider,
                    Lifecycle(identity, DomainSharedProjectionRebuildAction.Inspect) with
                    { CaptureInventoryFingerprint = Begin(identity, histories).CaptureInventoryFingerprint }).ConfigureAwait(false);
                inspection.AcceptedAggregateCount.ShouldBe(0);
                inspection.InventoryFingerprint.ShouldBe(current.InventoryFingerprint);
                continue;
            }
            current = await DispatchAsync(provider, Accumulate(identity, ordinal, aggregateId, events)).ConfigureAwait(false);
            ordinal++;
        }

        if (!invalidEnvelopePositions)
        {
            current = await DispatchAsync(provider, Finalize(identity, current)).ConfigureAwait(false);
            current.Phase.ShouldNotBe(DomainSharedProjectionRebuildPhase.Committed);
            bool emptyAggregate = histories.Any(history => history.Events.Length == 0);
            current.Status.ShouldBe(emptyAggregate ? ProjectionDispatchStatus.Failed : ProjectionDispatchStatus.Indeterminate);
            current.ReasonCode.ShouldBe(emptyAggregate
                ? ProjectionDispatchReasonCodes.DeliveryIdentityConflict : ProjectionDispatchReasonCodes.HandlerFailure);
        }

        // The refused capture promoted nothing: the active generation and every served document are unchanged.
        (await coordinator.GetStatusAsync(scope, TestContext.Current.CancellationToken).ConfigureAwait(false))
            .ActiveGeneration.ShouldBe(committedGeneration);
        var restarted = new SharedProjectionEpochCoordinator(store, store);
        var after = await WorksRuntimeIndexReader.ReadAsync(restarted, scope, TestContext.Current.CancellationToken, served).ConfigureAwait(false);
        after.IsAvailable.ShouldBeTrue();
        after.Generation.ShouldBe(before.Generation);
        WorkItemRuntimeHistoryStore.Serialize(await WorkItemRuntimeHistoryStore.ReadAsync(restarted, scope,
            after.Generation, seededId, TestContext.Current.CancellationToken).ConfigureAwait(false)).ShouldBe(historyBefore);
        var priorDocuments = before.Value.ShouldNotBeNull().Documents;
        var currentDocuments = after.Value.ShouldNotBeNull().Documents;
        currentDocuments.Keys.Order(StringComparer.Ordinal).ShouldBe(priorDocuments.Keys.Order(StringComparer.Ordinal));
        foreach ((string key, WorksRuntimeDocument? expected) in priorDocuments)
        {
            currentDocuments[key].ShouldNotBeNull().Value.GetRawText()
                .ShouldBe(expected.ShouldNotBeNull().Value.GetRawText());
        }

        WorkItemView view = await QueryWorkItemAsync(store, tenant, seededId).ConfigureAwait(false);
        view.Found.ShouldBeTrue();
        view.Estimated.ShouldBe(21m);
    }

    private static WorkItemRollUp RollUp(string tenantId, string aggregateId, decimal remaining)
        => new(
            new TenantId(tenantId),
            new WorkItemId(aggregateId),
            WorkItemStatus.Assigned,
            null,
            new OwnRemaining(remaining, Hour),
            new RolledRemaining(remaining, Hour),
            [new RolledRemaining(remaining, Hour)],
            [],
            1)
        {
            OwnEffort = new WorkItemEffort(remaining, Hour),
        };
}
