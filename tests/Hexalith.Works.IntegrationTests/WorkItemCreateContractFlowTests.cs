using System.Text.Json;

using Hexalith.EventStore.Client.Handlers;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.Contracts.Serialization;
using Hexalith.EventStore.DomainService;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.Events.Rejections;
using Hexalith.Works.Contracts.Models;
using Hexalith.Works.Contracts.Ports;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Projections;
using Hexalith.Works.Projections.Models;
using Hexalith.Works.Projections.Strategies;
using Hexalith.Works.Recovery;
using Hexalith.Works.Runtime;
using Hexalith.Works.Server.Aggregates;
using Shouldly;

namespace Hexalith.Works.IntegrationTests;

public sealed class WorkItemCreateContractFlowTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public void CreateWorkItem_contract_round_trip_replays_to_created_tenant_scoped_state()
    {
        CreateWorkItem command = CreateCommand();

        WorkItemCreated created = WorkItemAggregate.Handle(command, null)
            .Events
            .Single()
            .ShouldBeOfType<WorkItemCreated>();

        string json = JsonSerializer.Serialize(created, JsonOptions);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        root.TryGetProperty("messageId", out _).ShouldBeFalse();
        root.TryGetProperty("causationId", out _).ShouldBeFalse();
        root.TryGetProperty("userId", out _).ShouldBeFalse();
        root.TryGetProperty("metadata", out _).ShouldBeFalse();
        root.TryGetProperty("cloudEvent", out _).ShouldBeFalse();

        WorkItemCreated roundTripped = JsonSerializer.Deserialize<WorkItemCreated>(json, JsonOptions)
            .ShouldNotBeNull();

        var state = new WorkItemState();
        state.Apply(roundTripped);

        state.Status.ShouldBe(WorkItemStatus.Created);
        state.AggregateIdentity.ShouldNotBeNull().ToString().ShouldBe("tenant-alpha:work:work-001");
        state.Obligation.ShouldNotBeNull().Description.ShouldBe("Prepare the first tenant-scoped work item");
    }

    [Fact]
    public void CreateWorkItem_command_round_trips_with_reference_only_payload()
    {
        TenantId tenantId = new("tenant-alpha");
        var command = CreateCommand(
            tenantId: tenantId,
            initialEffort: new WorkItemEffort(5m, new Unit("point")),
            schedule: new WorkItemSchedule(Priority.Normal, new DateOnly(2026, 8, 20)),
            parent: new ParentWorkItemReference(tenantId, new WorkItemId("parent-001")),
            executorBinding: new ExecutorBinding(new PartyId("party-123"), Channel.Mcp, AuthorityLevel.Coordinate),
            conversationCorrelationId: new ConversationCorrelationId("conversation-456"));

        string json = JsonSerializer.Serialize(command, JsonOptions);
        json.ShouldContain("\"tenantId\"");
        json.ShouldContain("\"workItemId\"");
        json.ShouldContain("\"parent\"");
        json.ShouldContain("\"conversationCorrelationId\"");
        using (JsonDocument document = JsonDocument.Parse(json))
        {
            JsonElement executorBinding = document.RootElement.GetProperty("executorBinding");
            executorBinding.GetProperty("partyId").GetProperty("value").GetString().ShouldBe("party-123");
            executorBinding.GetProperty("channel").GetString().ShouldBe("Mcp");
        }

        json.ShouldNotContain("executorId");
        json.ShouldNotContain("partyName");
        json.ShouldNotContain("displayName");
        json.ShouldNotContain("emailAddress");
        json.ShouldNotContain("phoneNumber");
        json.ShouldNotContain("tenantName");
        json.ShouldNotContain("tenantProfile");
        json.ShouldNotContain("conversationTitle");
        json.ShouldNotContain("conversationMessage");
        json.ShouldNotContain("commentBody");
        json.ShouldNotContain("messageId");
        json.ShouldNotContain("causationId");
        json.ShouldNotContain("metadata");
        json.ShouldNotContain("UniqueIdHelper");
        json.ShouldNotContain("Guid");

        CreateWorkItem roundTripped = JsonSerializer.Deserialize<CreateWorkItem>(json, JsonOptions)
            .ShouldNotBeNull();

        roundTripped.TenantId.ShouldBe(command.TenantId);
        roundTripped.WorkItemId.ShouldBe(command.WorkItemId);
        roundTripped.Parent.ShouldBe(command.Parent);
        roundTripped.ExecutorBinding.ShouldBe(command.ExecutorBinding);
        roundTripped.ConversationCorrelationId.ShouldBe(command.ConversationCorrelationId);
    }

    [Fact]
    public void CreateWorkItem_with_optional_coordination_facts_round_trips_without_copying_sibling_data()
    {
        var effort = new WorkItemEffort(13m, new Unit("point"));
        var schedule = new WorkItemSchedule(Priority.High, new DateOnly(2026, 7, 15));
        TenantId tenantId = new("tenant-alpha");
        var parent = new ParentWorkItemReference(tenantId, new WorkItemId("parent-001"));
        var executor = new ExecutorBinding(new PartyId("party-123"), Channel.Email, AuthorityLevel.Contribute);
        var conversation = new ConversationCorrelationId("conversation-456");
        CreateWorkItem command = CreateCommand(
            tenantId: tenantId,
            initialEffort: effort,
            schedule: schedule,
            parent: parent,
            executorBinding: executor,
            conversationCorrelationId: conversation);

        WorkItemCreated created = WorkItemAggregate.Handle(command, null)
            .Events
            .Single()
            .ShouldBeOfType<WorkItemCreated>();

        string json = JsonSerializer.Serialize(created, JsonOptions);
        json.ShouldContain("\"partyId\"");
        json.ShouldContain("\"party-123\"");
        json.ShouldContain("\"channel\":\"Email\"");
        json.ShouldNotContain("executorId");
        json.ShouldNotContain("partyName");
        json.ShouldNotContain("displayName");
        json.ShouldNotContain("emailAddress");
        json.ShouldNotContain("phoneNumber");
        json.ShouldNotContain("tenantName");
        json.ShouldNotContain("tenantProfile");
        json.ShouldNotContain("conversationTitle");
        json.ShouldNotContain("conversationMessage");
        json.ShouldNotContain("commentBody");
        json.ShouldNotContain("messageId");
        json.ShouldNotContain("causationId");
        json.ShouldNotContain("metadata");
        json.ShouldNotContain("UniqueIdHelper");
        json.ShouldNotContain("Guid");

        WorkItemCreated roundTripped = JsonSerializer.Deserialize<WorkItemCreated>(json, JsonOptions)
            .ShouldNotBeNull();
        var state = new WorkItemState();
        state.Apply(roundTripped);

        state.InitialEffort.ShouldBe(effort);
        state.Remaining.ShouldBe(13m);
        state.Schedule.ShouldBe(schedule);
        state.Parent.ShouldBe(parent);
        state.Parent.ShouldNotBeNull().TenantId.ShouldBe(tenantId);
        state.ExecutorBinding.ShouldBe(executor);
        state.ExecutorBinding.ShouldNotBeNull().PartyId.ShouldBe(new PartyId("party-123"));
        state.ExecutorBinding.ShouldNotBeNull().Channel.ShouldBe(Channel.Email);
        state.ConversationCorrelationId.ShouldBe(conversation);
    }

    [Fact]
    public void CreateWorkItem_without_conversation_correlation_id_round_trips_without_comment_storage()
    {
        WorkItemCreated created = WorkItemAggregate.Handle(CreateCommand(conversationCorrelationId: null), null)
            .Events
            .Single()
            .ShouldBeOfType<WorkItemCreated>();

        string json = JsonSerializer.Serialize(created, JsonOptions);
        json.ShouldNotContain("conversationMessages");
        json.ShouldNotContain("comments");
        json.ShouldNotContain("commentStore");

        WorkItemCreated roundTripped = JsonSerializer.Deserialize<WorkItemCreated>(json, JsonOptions)
            .ShouldNotBeNull();
        var state = new WorkItemState();
        state.Apply(roundTripped);

        roundTripped.ConversationCorrelationId.ShouldBeNull();
        state.ConversationCorrelationId.ShouldBeNull();
        state.Status.ShouldBe(WorkItemStatus.Created);
    }

    [Fact]
    public void CreateWorkItem_with_cross_tenant_parent_reference_serializes_rejection_only()
    {
        CreateWorkItem command = CreateCommand(
            tenantId: new TenantId("tenant-alpha"),
            parent: new ParentWorkItemReference(new TenantId("tenant-beta"), new WorkItemId("parent-001")));

        var result = WorkItemAggregate.Handle(command, null);

        result.IsRejection.ShouldBeTrue();
        result.IsSuccess.ShouldBeFalse();
        WorkItemCannotReferenceParentFromAnotherTenant rejection = result.Events
            .Single()
            .ShouldBeOfType<WorkItemCannotReferenceParentFromAnotherTenant>();

        string json = JsonSerializer.Serialize(rejection, JsonOptions);
        WorkItemCannotReferenceParentFromAnotherTenant roundTripped =
            JsonSerializer.Deserialize<WorkItemCannotReferenceParentFromAnotherTenant>(json, JsonOptions)
                .ShouldNotBeNull();

        roundTripped.TenantId.ShouldBe(command.TenantId);
        roundTripped.WorkItemId.ShouldBe(command.WorkItemId);
        roundTripped.Parent.TenantId.ShouldBe(new TenantId("tenant-beta"));
        roundTripped.Parent.WorkItemId.ShouldBe(new WorkItemId("parent-001"));
    }

    [Fact]
    public void CreateWorkItem_with_invalid_tree_shape_serializes_specific_rejection_payloads_without_envelope()
    {
        TenantId tenantId = new("tenant-alpha");
        ParentWorkItemReference existingParent = new(tenantId, new WorkItemId("parent-001"));
        ParentWorkItemReference proposedParent = new(tenantId, new WorkItemId("parent-002"));
        IEventPayload[] rejections =
        [
            new WorkItemCannotReferenceSecondParent(tenantId, new WorkItemId("work-001"), existingParent, proposedParent),
            new WorkItemTreeCycleRejected(tenantId, new WorkItemId("work-001"), proposedParent, new WorkItemId("work-001")),
            new WorkItemTreeDepthExceeded(tenantId, new WorkItemId("work-001"), proposedParent, 32, 33),
        ];

        foreach (IEventPayload rejection in rejections)
        {
            string json = JsonSerializer.Serialize(rejection, rejection.GetType(), JsonOptions);
            using JsonDocument document = JsonDocument.Parse(json);

            foreach (string envelopeField in WorkItemV1Catalog.EnvelopeFields)
            {
                document.RootElement.TryGetProperty(envelopeField, out _)
                    .ShouldBeFalse($"{rejection.GetType().Name} must not embed EventStore envelope metadata.");
            }

            IEventPayload roundTripped = (IEventPayload)JsonSerializer.Deserialize(json, rejection.GetType(), JsonOptions)
                .ShouldNotBeNull();
            roundTripped.ShouldBe(rejection);
        }
    }

    [Fact]
    public void CreateWorkItem_without_estimate_round_trips_without_materializing_remaining()
    {
        WorkItemCreated created = WorkItemAggregate.Handle(CreateCommand(initialEffort: null), null)
            .Events
            .Single()
            .ShouldBeOfType<WorkItemCreated>();

        string json = JsonSerializer.Serialize(created, JsonOptions);
        json.ShouldNotContain("remaining");

        WorkItemCreated roundTripped = JsonSerializer.Deserialize<WorkItemCreated>(json, JsonOptions)
            .ShouldNotBeNull();
        var state = new WorkItemState();
        state.Apply(roundTripped);

        state.InitialEffort.ShouldBeNull();
        state.Remaining.ShouldBeNull();
        state.IsCompletedByRemaining.ShouldBeFalse();
        state.Status.ShouldBe(WorkItemStatus.Created);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void CreateWorkItem_without_obligation_returns_serializable_rejection_only(string? obligation)
    {
        CreateWorkItem command = CreateCommand(obligation: obligation);

        var result = WorkItemAggregate.Handle(command, null);

        result.IsRejection.ShouldBeTrue();
        result.IsSuccess.ShouldBeFalse();
        result.Events.Count.ShouldBe(1);
        result.Events.Single().ShouldBeAssignableTo<IRejectionEvent>();
        WorkItemCannotBeCreatedWithoutObligation rejection = result.Events
            .Single()
            .ShouldBeOfType<WorkItemCannotBeCreatedWithoutObligation>();

        string json = JsonSerializer.Serialize(rejection, JsonOptions);
        WorkItemCannotBeCreatedWithoutObligation roundTripped =
            JsonSerializer.Deserialize<WorkItemCannotBeCreatedWithoutObligation>(json, JsonOptions)
                .ShouldNotBeNull();

        var state = new WorkItemState();
        state.Apply(roundTripped);

        roundTripped.TenantId.ShouldBe(command.TenantId);
        roundTripped.WorkItemId.ShouldBe(command.WorkItemId);
        state.Status.ShouldBe(WorkItemStatus.Unknown);
        state.AggregateIdentity.ShouldBeNull();
    }

    [Fact]
    public void CreateWorkItem_preserves_padded_obligation_verbatim_on_replay()
    {
        const string padded = "  Prepare the padded obligation  ";
        WorkItemCreated created = WorkItemAggregate.Handle(CreateCommand(obligation: padded), null)
            .Events
            .Single()
            .ShouldBeOfType<WorkItemCreated>();

        created.Obligation.Description.ShouldBe(padded);

        string json = JsonSerializer.Serialize(created, JsonOptions);
        WorkItemCreated roundTripped = JsonSerializer.Deserialize<WorkItemCreated>(json, JsonOptions)
            .ShouldNotBeNull();
        var state = new WorkItemState();
        state.Apply(roundTripped);

        state.Obligation.ShouldNotBeNull().Description.ShouldBe(padded);
    }

    [Fact]
    public async Task PaddedBoundaryObligationsSurviveProductionDecodersAndAggregateReplayAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string paddedCreate = "  " + new string('p', WorkItemObligationPolicy.MaxTrimmedLength) + "  ";
        string paddedSpawn = "\t" + new string('c', WorkItemObligationPolicy.MaxTrimmedLength) + "\r\n";
        CreateWorkItem create = CreateCommand(obligation: paddedCreate);
        TenantId tenant = create.TenantId;
        WorkItemId parent = create.WorkItemId;
        var child = new WorkItemId("padded-child");
        var aggregate = new WorkItemEventStoreAggregate();

        DomainResult creation = await aggregate.ProcessAsync(CreateCommandEnvelope(tenant.Value, parent.Value, create), null, ct)
            .ConfigureAwait(true);
        WorkItemCreated created = creation.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemCreated>();
        created.Sequence.ShouldBe(1);
        created.Obligation.Description.ShouldBe(paddedCreate);
        byte[] createBytes = JsonSerializer.SerializeToUtf8Bytes(created);
        AssertProductionObligationDecoders(createBytes, typeof(WorkItemCreated), tenant, parent, 1).ShouldBe(created);
        EventEnvelope createdEnvelope = CreateEventEnvelope(tenant.Value, parent.Value, 1, typeof(WorkItemCreated).FullName!, createBytes);

        var parentHistory = new DomainServiceCurrentState(null, [createdEnvelope], 0, 1);
        WorkItemState replayedParent = DomainStateReplay.Rehydrate<WorkItemState>(parentHistory).ShouldNotBeNull();
        replayedParent.Obligation.ShouldNotBeNull().Description.ShouldBe(paddedCreate);

        JsonElement snapshotJson = JsonSerializer.SerializeToElement(replayedParent, EventStorePayloadSerialization.Options);
        var snapshotOnly = new DomainServiceCurrentState(snapshotJson, [], 1, 1);
        WorkItemState restoredParent = DomainStateReplay.Rehydrate<WorkItemState>(snapshotOnly).ShouldNotBeNull();
        restoredParent.Sequence.ShouldBe(1);
        restoredParent.Obligation.ShouldNotBeNull().Description.ShouldBe(paddedCreate);

        var command = new SpawnChild(tenant, parent, child, paddedSpawn);
        DomainResult spawn = await aggregate.ProcessAsync(CreateCommandEnvelope(tenant.Value, parent.Value, command), parentHistory, ct)
            .ConfigureAwait(true);
        ChildSpawned spawned = spawn.Events.ShouldHaveSingleItem().ShouldBeOfType<ChildSpawned>();
        spawned.Sequence.ShouldBe(2);
        spawned.Obligation.Description.ShouldBe(paddedSpawn);
        byte[] spawnBytes = JsonSerializer.SerializeToUtf8Bytes(spawned);
        AssertProductionObligationDecoders(spawnBytes, typeof(ChildSpawned), tenant, parent, 2).ShouldBe(spawned);
        EventEnvelope spawnedEnvelope = CreateEventEnvelope(tenant.Value, parent.Value, 2, typeof(ChildSpawned).FullName!, spawnBytes);
        var fullHistory = new DomainServiceCurrentState(null, [createdEnvelope, spawnedEnvelope], 0, 2);
        WorkItemState replayed = DomainStateReplay.Rehydrate<WorkItemState>(fullHistory).ShouldNotBeNull();
        replayed.Sequence.ShouldBe(2);
        replayed.Obligation.ShouldNotBeNull().Description.ShouldBe(paddedCreate);
        replayed.SpawnedChildWorkItemIds.ShouldBe([child]);

        JsonElement snapshotWithTail = JsonSerializer.SerializeToElement(
            new DomainServiceCurrentState(snapshotJson, [spawnedEnvelope], 1, 2), JsonOptions);
        WorkItemState restoredWithTail = DomainStateReplay.Rehydrate<WorkItemState>(snapshotWithTail).ShouldNotBeNull();
        restoredWithTail.Sequence.ShouldBe(2);
        restoredWithTail.Obligation.ShouldNotBeNull().Description.ShouldBe(paddedCreate);
        restoredWithTail.SpawnedChildWorkItemIds.ShouldBe([child]);
    }

    /// <summary>Restores ordered membership from a production snapshot and normalizes legacy nulls and repeats.</summary>
    [Theory]
    [InlineData(null, true, true)]
    [InlineData("""[{"value":"child-z"},null,{"value":"child-a"},{"value":"child-z"}]""", true, false)]
    [InlineData("null", false, false)]
    [InlineData("[]", false, false)]
    [InlineData(null, false, false)]
    public void SnapshotOnlyReplayRestoresSpawnedChildren(string? snapshotChildren, bool hasChildren, bool foldChildren)
    {
        CreateWorkItem command = CreateCommand(obligation: "  preserve the original obligation  ");
        var state = new WorkItemState();
        state.Apply(WorkItemAggregate.Handle(command, null).Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemCreated>());
        var firstChild = new WorkItemId("child-z");
        var secondChild = new WorkItemId("child-a");
        var appendedChild = new WorkItemId("child-m");
        if (foldChildren)
        {
            foreach (WorkItemId child in new[] { firstChild, secondChild })
            {
                var spawn = new SpawnChild(command.TenantId, command.WorkItemId, child, "Create the recorded child");
                state.Apply(WorkItemAggregate.Handle(spawn, state).Events.ShouldHaveSingleItem().ShouldBeOfType<ChildSpawned>());
            }

            state.Sequence.ShouldBe(3);
            state.SpawnedChildWorkItemIds.ShouldBe([firstChild, secondChild]);
        }

        var snapshot = JsonSerializer.SerializeToNode(state, JsonOptions).ShouldNotBeNull().AsObject();
        if (!foldChildren)
        {
            if (snapshotChildren is null)
                snapshot.Remove("spawnedChildWorkItemIds");
            else
                snapshot["spawnedChildWorkItemIds"] = System.Text.Json.Nodes.JsonNode.Parse(snapshotChildren);
        }

        long snapshotSequence = state.Sequence;
        JsonElement snapshotJson = JsonSerializer.SerializeToElement(snapshot, JsonOptions);
        var snapshotOnly = new DomainServiceCurrentState(snapshotJson, [], snapshotSequence, snapshotSequence);
        WorkItemState replayed = DomainStateReplay.Rehydrate<WorkItemState>(snapshotOnly).ShouldNotBeNull();

        replayed.Sequence.ShouldBe(snapshotSequence);
        replayed.Obligation.ShouldNotBeNull().Description.ShouldBe(command.Obligation);
        replayed.SpawnedChildWorkItemIds.ShouldBe(hasChildren ? [firstChild, secondChild] : []);

        // The tail repeats an id already in a populated snapshot, then repeats the same id
        // again before appending a new child. Both forms of duplicate are suppressed.
        var withTail = new DomainServiceCurrentState(snapshotJson,
            [TailSpawn(firstChild, snapshotSequence + 1), TailSpawn(firstChild, snapshotSequence + 2),
                TailSpawn(appendedChild, snapshotSequence + 3)], snapshotSequence, snapshotSequence + 3);
        WorkItemState replayedWithTail = DomainStateReplay.Rehydrate<WorkItemState>(withTail).ShouldNotBeNull();
        replayedWithTail.Sequence.ShouldBe(snapshotSequence + 3);
        replayedWithTail.Obligation.ShouldNotBeNull().Description.ShouldBe(command.Obligation);
        replayedWithTail.SpawnedChildWorkItemIds.ShouldBe(hasChildren
            ? [firstChild, secondChild, appendedChild] : [firstChild, appendedChild]);

        EventEnvelope TailSpawn(WorkItemId child, long sequence)
        {
            var spawned = new ChildSpawned(command.WorkItemId.Value, sequence, command.TenantId,
                command.WorkItemId, child, new Obligation("Create the recorded child"));
            return CreateEventEnvelope(command.TenantId.Value, command.WorkItemId.Value, sequence,
                typeof(ChildSpawned).FullName!, JsonSerializer.SerializeToUtf8Bytes(spawned));
        }
    }

    [Theory]
    [InlineData("pascalCaseStream")]
    [InlineData("camelCaseStream")]
    public async Task HistoricalOversizedObligationsReplayVerbatimAcrossProductionDecodersAndStateAsync(string streamPropertyName)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string fixturePath = Path.Combine(AppContext.BaseDirectory, "MigrationFixtures", "OversizedObligationPreChangeStream.v1.json");
        File.Exists(fixturePath).ShouldBeTrue($"Expected checked-in oversized obligation fixture at '{fixturePath}'.");

        using JsonDocument fixture = JsonDocument.Parse(await File.ReadAllTextAsync(fixturePath, ct).ConfigureAwait(true));
        JsonElement root = fixture.RootElement;
        var tenant = new TenantId(root.GetProperty("tenantId").GetString().ShouldNotBeNull());
        var workItem = new WorkItemId(root.GetProperty("workItemId").GetString().ShouldNotBeNull());
        var childWorkItem = new WorkItemId(root.GetProperty("childWorkItemId").GetString().ShouldNotBeNull());

        List<EventEnvelope> rawEnvelopes = [];
        List<EventEnvelope> fullNameEnvelopes = [];
        var state = new WorkItemState();
        var rollUp = new WorkItemRollUpProjection();
        var queue = new WhatsNextQueueProjection();
        string? expectedCreatedObligation = null;
        string? expectedSpawnedObligation = null;
        JsonElement snapshotAtCreate = default;

        foreach (JsonElement entry in root.GetProperty(streamPropertyName).EnumerateArray())
        {
            long sequence = entry.GetProperty("sequenceNumber").GetInt64();
            string eventTypeName = entry.GetProperty("eventTypeName").GetString().ShouldNotBeNull();
            JsonElement payloadElement = entry.GetProperty("payload");
            byte[] payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payloadElement);

            string rawDescription = payloadElement.EnumerateObject()
                .First(field => string.Equals(field.Name, "Obligation", StringComparison.OrdinalIgnoreCase))
                .Value.EnumerateObject()
                .First(field => string.Equals(field.Name, "Description", StringComparison.OrdinalIgnoreCase))
                .Value.GetString()
                .ShouldNotBeNull();
            WorkItemObligationPolicy.ExceedsMaxLength(rawDescription).ShouldBeTrue();
            rawDescription.ShouldBe(rawDescription.Trim(), "The previous writer trimmed the description before persisting it.");
            rawDescription.Length.ShouldBe(WorkItemObligationPolicy.MaxTrimmedLength + 1);

            Type expectedType = eventTypeName switch
            {
                nameof(WorkItemCreated) => typeof(WorkItemCreated),
                nameof(ChildSpawned) => typeof(ChildSpawned),
                _ => throw new InvalidOperationException($"Unexpected fixture event type '{eventTypeName}'."),
            };

            IEventPayload viaEventStoreOptions = AssertProductionObligationDecoders(payloadBytes, expectedType, tenant, workItem, sequence);

            switch (viaEventStoreOptions)
            {
                case WorkItemCreated created:
                    created.Obligation.Description.ShouldBe(rawDescription);
                    expectedCreatedObligation = rawDescription;
                    state.Apply(created);
                    snapshotAtCreate = JsonSerializer.SerializeToElement(state, EventStorePayloadSerialization.Options);
                    break;
                case ChildSpawned spawned:
                    spawned.Obligation.Description.ShouldBe(rawDescription);
                    expectedSpawnedObligation = rawDescription;
                    state.Apply(spawned);
                    break;
                default:
                    throw new InvalidOperationException($"Unexpected decoded payload '{viaEventStoreOptions.GetType().Name}'.");
            }

            var delivery = new WorkItemRollUpEvent(tenant, workItem, sequence, viaEventStoreOptions);
            rollUp.Project(delivery);
            _ = queue.Project(delivery);

            rawEnvelopes.Add(CreateEventEnvelope(tenant.Value, workItem.Value, sequence, eventTypeName, payloadBytes));
            fullNameEnvelopes.Add(CreateEventEnvelope(tenant.Value, workItem.Value, sequence, expectedType.FullName!, payloadBytes));
        }

        expectedCreatedObligation.ShouldNotBeNull();
        expectedSpawnedObligation.ShouldNotBeNull();
        state.Status.ShouldBe(WorkItemStatus.Created);
        state.Sequence.ShouldBe(2);
        state.Obligation.ShouldNotBeNull().Description.ShouldBe(expectedCreatedObligation);
        state.SpawnedChildWorkItemIds.ShouldBe([childWorkItem]);

        WorkItemRollUp projected = rollUp.Get(tenant, workItem).ShouldNotBeNull();
        projected.Status.ShouldBe(WorkItemStatus.Created);
        projected.LatestAcceptedSourceSequence.ShouldBe(2);
        projected.Degraded.ShouldBeFalse();
        projected.ProjectionDiagnostics.ShouldBeEmpty();
        projected.ChildWorkItemIds.ShouldBe([childWorkItem]);

        WorkItemRollUp child = rollUp.Get(tenant, childWorkItem).ShouldNotBeNull();
        child.Status.ShouldBe(WorkItemStatus.Created);
        child.Parent.ShouldBe(new ParentWorkItemReference(tenant, workItem));
        child.LatestAcceptedSourceSequence.ShouldBe(1);
        child.Degraded.ShouldBeFalse();
        child.ProjectionDiagnostics.ShouldBeEmpty();
        queue.WhatsNext(tenant).ShouldBeEmpty();

        var binding = new ExecutorBinding(new PartyId("party-legacy"), Channel.Mcp, AuthorityLevel.Coordinate);
        var assigned = new WorkItemAssigned(workItem.Value, 3, tenant, workItem, binding);
        var assignment = new WorkItemRollUpEvent(tenant, workItem, 3, assigned);
        rollUp.Project(assignment);
        _ = queue.Project(assignment);
        WhatsNextItem next = queue.WhatsNext(tenant, rollUp.Get).ShouldHaveSingleItem();
        next.WorkItemId.ShouldBe(workItem);
        next.Status.ShouldBe(WorkItemStatus.Assigned);
        next.LatestAcceptedSourceSequence.ShouldBe(3);

        // Rehydrate the historical oversized stream through WorkItemEventStoreAggregate.ProcessAsync
        // (raw-event replay, a snapshot alone, and a wire snapshot with a committed tail).
        // New SpawnChild commands still apply the current admission policy after each replay path.
        var currentState = new DomainServiceCurrentState(
            SnapshotState: null,
            Events: rawEnvelopes,
            LastSnapshotSequence: 0,
            CurrentSequence: 2);
        var fullNameState = currentState with { Events = fullNameEnvelopes };
        var snapshotState = new DomainServiceCurrentState(
            SnapshotState: JsonSerializer.SerializeToElement(state, EventStorePayloadSerialization.Options),
            Events: [],
            LastSnapshotSequence: 2,
            CurrentSequence: 2);
        JsonElement snapshotWithTail = JsonSerializer.SerializeToElement(new DomainServiceCurrentState(
            SnapshotState: snapshotAtCreate,
            Events: [fullNameEnvelopes[1]],
            LastSnapshotSequence: 1,
            CurrentSequence: 2), JsonOptions);
        var aggregate = new WorkItemEventStoreAggregate();
        var nextChild = new WorkItemId("child-after-legacy-002");

        const string secretSentinel = "POST-HISTORICAL-OVERLIMIT-OBLIGATION-SECRET";
        string overLimitObligation = secretSentinel + new string('z', WorkItemObligationPolicy.MaxTrimmedLength + 1 - secretSentinel.Length);

        string paddedFollowUp = "\t" + new string('f', WorkItemObligationPolicy.MaxTrimmedLength) + "\r\n";
        foreach (object rehydratedState in new object[] { currentState, fullNameState, snapshotState, snapshotWithTail })
        {
            WorkItemState replayed = DomainStateReplay.Rehydrate<WorkItemState>(rehydratedState).ShouldNotBeNull();
            replayed.Obligation.ShouldNotBeNull().Description.ShouldBe(expectedCreatedObligation);
            replayed.Sequence.ShouldBe(2);
            replayed.SpawnedChildWorkItemIds.ShouldBe([childWorkItem]);

            DomainResult validFollowUp = await aggregate.ProcessAsync(
                CreateCommandEnvelope(tenant.Value, workItem.Value, new SpawnChild(tenant, workItem, nextChild, paddedFollowUp)),
                rehydratedState,
                ct).ConfigureAwait(true);
            validFollowUp.IsSuccess.ShouldBeTrue();
            ChildSpawned followUpEvent = validFollowUp.Events.ShouldHaveSingleItem().ShouldBeOfType<ChildSpawned>();
            followUpEvent.Sequence.ShouldBe(3);
            followUpEvent.Obligation.Description.ShouldBe(paddedFollowUp);

            DomainResult blankFollowUp = await aggregate.ProcessAsync(
                CreateCommandEnvelope(tenant.Value, workItem.Value, new SpawnChild(tenant, workItem, nextChild, "\t\r\n")),
                rehydratedState,
                ct).ConfigureAwait(true);
            blankFollowUp.IsRejection.ShouldBeTrue();
            blankFollowUp.Events.ShouldHaveSingleItem()
                .ShouldBe(new WorkItemCannotBeCreatedWithoutObligation(tenant, nextChild));

            DomainResult rejectedFollowUp = await aggregate.ProcessAsync(
                CreateCommandEnvelope(tenant.Value, workItem.Value, new SpawnChild(tenant, workItem, nextChild, overLimitObligation)),
                rehydratedState,
                ct).ConfigureAwait(true);
            rejectedFollowUp.IsRejection.ShouldBeTrue();
            WorkItemTransitionRejected rejection = rejectedFollowUp.Events.ShouldHaveSingleItem()
                .ShouldBeOfType<WorkItemTransitionRejected>();
            rejection.TenantId.ShouldBe(tenant);
            rejection.WorkItemId.ShouldBe(workItem);
            rejection.FromStatus.ShouldBe(WorkItemStatus.Created);
            rejection.AttemptedAct.ShouldBe(nameof(SpawnChild));
            JsonSerializer.Serialize(rejection).ShouldNotContain(secretSentinel, Case.Insensitive);
        }

        // Older producers could also persist the oversized description in the child's own create stream.
        var parent = new ParentWorkItemReference(tenant, workItem);
        var childCreated = new WorkItemCreated(childWorkItem.Value, 1, tenant, childWorkItem,
            new Obligation(expectedSpawnedObligation.ShouldNotBeNull()), Parent: parent);
        byte[] childBytes = streamPropertyName == "camelCaseStream"
            ? JsonSerializer.SerializeToUtf8Bytes(childCreated, JsonOptions)
            : JsonSerializer.SerializeToUtf8Bytes(childCreated);
        AssertProductionObligationDecoders(childBytes, typeof(WorkItemCreated), tenant, childWorkItem, 1).ShouldBe(childCreated);
        var childHistory = new DomainServiceCurrentState(null,
            [CreateEventEnvelope(tenant.Value, childWorkItem.Value, 1, typeof(WorkItemCreated).FullName!, childBytes)], 0, 1);
        WorkItemState replayedChild = DomainStateReplay.Rehydrate<WorkItemState>(childHistory).ShouldNotBeNull();
        replayedChild.Sequence.ShouldBe(1);
        replayedChild.Obligation.ShouldNotBeNull().Description.ShouldBe(expectedSpawnedObligation);
        replayedChild.Parent.ShouldBe(parent);
        JsonElement childSnapshot = JsonSerializer.SerializeToElement(replayedChild, JsonOptions);
        WorkItemState snapshotChild = DomainStateReplay.Rehydrate<WorkItemState>(
            new DomainServiceCurrentState(childSnapshot, [], 1, 1)).ShouldNotBeNull();
        snapshotChild.Sequence.ShouldBe(1);
        snapshotChild.Obligation.ShouldNotBeNull().Description.ShouldBe(expectedSpawnedObligation);
        snapshotChild.Parent.ShouldBe(parent);

        // A subsequent non-obligation act can proceed without revalidating the child's history.
        DomainResult childAssignment = await aggregate.ProcessAsync(
            CreateCommandEnvelope(tenant.Value, childWorkItem.Value, new AssignWorkItem(tenant, childWorkItem, binding)),
            childHistory, ct).ConfigureAwait(true);
        childAssignment.IsSuccess.ShouldBeTrue();
        childAssignment.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemAssigned>().Sequence.ShouldBe(2);
    }

    private static IEventPayload AssertProductionObligationDecoders(
        byte[] payloadBytes, Type expectedType, TenantId tenant, WorkItemId aggregateId, long sequence)
    {
        IEventPayload expected = (IEventPayload)JsonSerializer
            .Deserialize(payloadBytes, expectedType, EventStorePayloadSerialization.Options)
            .ShouldNotBeNull();
        foreach (string discriminator in new[] { expectedType.Name, expectedType.FullName! })
        {
            WorksEventDecoder.Decode(discriminator, payloadBytes).ShouldBe(expected);
            WorksRecoveryEventDecoder.Decode(discriminator, payloadBytes).ShouldBe(expected);
            var projectionDto = new ProjectionEventDto(discriminator, payloadBytes, "json", sequence, DateTimeOffset.UnixEpoch, "corr-replay");
            WorkItemProjectionEventDecodeResult projectionResult = WorkItemProjectionEventDecoder.Decode(
                projectionDto, tenant, aggregateId, "corr-replay", null);
            projectionResult.KnownEventType.ShouldBeTrue();
            projectionResult.Malformed.ShouldBeFalse();
            projectionResult.Payload.ShouldBe(expected);
        }

        return expected;
    }

    [Fact]
    public void WorkItemCreated_carries_expectation_reference_and_never_an_interpreted_expectation()
    {
        var reference = new ExpectationReference("expectation-ref-001");
        var created = new WorkItemCreated(
            "work-001",
            1,
            new TenantId("tenant-alpha"),
            new WorkItemId("work-001"),
            new Obligation("Prepare the first tenant-scoped work item", reference));

        string json = JsonSerializer.Serialize(created, JsonOptions);

        // The stable expectation reference is carried on the obligation...
        json.ShouldContain("\"reference\"");
        json.ShouldContain("\"value\":\"expectation-ref-001\"");

        // ...but the interpreted-on-demand Expectation (InterpretedValue) is never serialized into the event.
        json.ShouldNotContain("interpretedValue");

        WorkItemCreated roundTripped = JsonSerializer.Deserialize<WorkItemCreated>(json, JsonOptions)
            .ShouldNotBeNull();
        var state = new WorkItemState();
        state.Apply(roundTripped);

        Obligation obligation = state.Obligation.ShouldNotBeNull();
        obligation.Reference.ShouldBe(reference);
        obligation.Reference.ShouldNotBeNull().Value.ShouldBe("expectation-ref-001");
    }

    [Fact]
    public void Obligation_payload_without_expectation_reference_field_deserializes_as_reference_only()
    {
        // A WorkItemCreated/Obligation payload written before the optional expectation reference
        // existed must still deserialize: the additive, nullable field reconstructs as a null reference.
        const string legacyObligationJson = "{\"description\":\"Prepare the first tenant-scoped work item\"}";

        Obligation obligation = JsonSerializer.Deserialize<Obligation>(legacyObligationJson, JsonOptions)
            .ShouldNotBeNull();

        obligation.Description.ShouldBe("Prepare the first tenant-scoped work item");
        obligation.Reference.ShouldBeNull();
    }

    private static CreateWorkItem CreateCommand(
        TenantId? tenantId = null,
        WorkItemEffort? initialEffort = null,
        WorkItemSchedule? schedule = null,
        ParentWorkItemReference? parent = null,
        ExecutorBinding? executorBinding = null,
        ConversationCorrelationId? conversationCorrelationId = null,
        string? obligation = "Prepare the first tenant-scoped work item")
        => new(
            tenantId ?? new TenantId("tenant-alpha"),
            new WorkItemId("work-001"),
            obligation,
            initialEffort,
            schedule,
            parent,
            executorBinding,
            conversationCorrelationId);

    private static EventEnvelope CreateEventEnvelope(
        string tenantId,
        string aggregateId,
        long sequence,
        string eventTypeName,
        byte[] payload)
        => new(
            new EventMetadata(
                MessageId: $"01ARZ3NDEKTSV4RRFFQ69G5F{sequence:D2}",
                AggregateId: aggregateId,
                AggregateType: nameof(WorkItemState),
                TenantId: tenantId,
                Domain: "work",
                SequenceNumber: sequence,
                GlobalPosition: sequence,
                Timestamp: DateTimeOffset.UnixEpoch.AddMinutes(sequence),
                CorrelationId: "01ARZ3NDEKTSV4RRFFQ69G5FAV",
                CausationId: "01ARZ3NDEKTSV4RRFFQ69G5FAV",
                UserId: "migration-test",
                DomainServiceVersion: "v1",
                EventTypeName: eventTypeName,
                MetadataVersion: 1,
                SerializationFormat: "json"),
            payload,
            Extensions: null);

    private static CommandEnvelope CreateCommandEnvelope<TCommand>(string tenantId, string aggregateId, TCommand command)
        where TCommand : class
        => new(
            MessageId: "01ARZ3NDEKTSV4RRFFQ69G5FZ9",
            TenantId: tenantId,
            Domain: "work",
            AggregateId: aggregateId,
            CommandType: typeof(TCommand).Name,
            Payload: JsonSerializer.SerializeToUtf8Bytes(command, typeof(TCommand)),
            CorrelationId: "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            CausationId: null,
            UserId: "migration-test",
            Extensions: null);
}
