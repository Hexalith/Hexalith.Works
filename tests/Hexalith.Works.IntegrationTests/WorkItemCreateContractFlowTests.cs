using System.Text.Json;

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

        string paddedAtMax = "  " + new string('m', WorkItemObligationPolicy.MaxTrimmedLength) + "  ";
        WorkItemCreated maxCreated = WorkItemAggregate.Handle(CreateCommand(obligation: paddedAtMax), null)
            .Events
            .Single()
            .ShouldBeOfType<WorkItemCreated>();

        string maxJson = JsonSerializer.Serialize(maxCreated, JsonOptions);
        WorkItemCreated maxRoundTripped = JsonSerializer.Deserialize<WorkItemCreated>(maxJson, JsonOptions)
            .ShouldNotBeNull();
        var maxState = new WorkItemState();
        maxState.Apply(maxRoundTripped);

        maxState.Obligation.ShouldNotBeNull().Description.ShouldBe(paddedAtMax);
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
        var state = new WorkItemState();
        var rollUp = new WorkItemRollUpProjection();
        var queue = new WhatsNextQueueProjection();
        string? expectedCreatedObligation = null;
        string? expectedSpawnedObligation = null;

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
            rawDescription.AsSpan().Trim().Length.ShouldBe(WorkItemObligationPolicy.MaxTrimmedLength + 1);

            Type expectedType = eventTypeName switch
            {
                nameof(WorkItemCreated) => typeof(WorkItemCreated),
                nameof(ChildSpawned) => typeof(ChildSpawned),
                _ => throw new InvalidOperationException($"Unexpected fixture event type '{eventTypeName}'."),
            };

            // 1. EventStorePayloadSerialization.Options
            IEventPayload viaEventStoreOptions = (IEventPayload)JsonSerializer
                .Deserialize(payloadBytes, expectedType, EventStorePayloadSerialization.Options)
                .ShouldNotBeNull();

            // 2. WorksEventDecoder
            IEventPayload viaWorksDecoder = WorksEventDecoder.Decode(eventTypeName, payloadBytes).ShouldNotBeNull();
            viaWorksDecoder.ShouldBe(viaEventStoreOptions);

            // 3. WorksRecoveryEventDecoder (short and full type names)
            IEventPayload viaRecoveryDecoder = WorksRecoveryEventDecoder.Decode(eventTypeName, payloadBytes);
            viaRecoveryDecoder.ShouldBe(viaEventStoreOptions);
            IEventPayload viaRecoveryDecoderFullName = WorksRecoveryEventDecoder.Decode(expectedType.FullName!, payloadBytes);
            viaRecoveryDecoderFullName.ShouldBe(viaEventStoreOptions);

            // 4. WorkItemProjectionEventDecoder
            var projectionDto = new ProjectionEventDto(eventTypeName, payloadBytes, "json", sequence, DateTimeOffset.UnixEpoch, "corr-legacy");
            WorkItemProjectionEventDecodeResult projectionResult = WorkItemProjectionEventDecoder.Decode(
                projectionDto, tenant, workItem, "corr-legacy", null);
            projectionResult.KnownEventType.ShouldBeTrue();
            projectionResult.Malformed.ShouldBeFalse();
            projectionResult.Payload.ShouldBe(viaEventStoreOptions);

            // 5. WorkItemState.Apply and read-model projections
            switch (viaEventStoreOptions)
            {
                case WorkItemCreated created:
                    created.Obligation.Description.ShouldBe(rawDescription);
                    expectedCreatedObligation = rawDescription;
                    state.Apply(created);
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
        queue.WhatsNext(tenant).ShouldBeEmpty();

        // Rehydrate the historical oversized stream through WorkItemEventStoreAggregate.ProcessAsync
        // (both raw-event replay and SnapshotState carrying the 4,001-char Obligation):
        // a valid follow-up SpawnChild succeeds, while a new over-limit SpawnChild rejects without echoing.
        var currentState = new DomainServiceCurrentState(
            SnapshotState: null,
            Events: rawEnvelopes,
            LastSnapshotSequence: 0,
            CurrentSequence: 2);
        var snapshotState = new DomainServiceCurrentState(
            SnapshotState: state,
            Events: [],
            LastSnapshotSequence: 2,
            CurrentSequence: 2);
        var aggregate = new WorkItemEventStoreAggregate();
        var nextChild = new WorkItemId("child-after-legacy-002");

        const string secretSentinel = "POST-HISTORICAL-OVERLIMIT-OBLIGATION-SECRET";
        string overLimitObligation = secretSentinel + new string('z', WorkItemObligationPolicy.MaxTrimmedLength + 1 - secretSentinel.Length);

        foreach (DomainServiceCurrentState rehydratedState in new[] { currentState, snapshotState })
        {
            DomainResult validFollowUp = await aggregate.ProcessAsync(
                CreateCommandEnvelope(tenant.Value, workItem.Value, new SpawnChild(tenant, workItem, nextChild, "  Valid post-historical child  ")),
                rehydratedState,
                ct).ConfigureAwait(true);
            validFollowUp.IsSuccess.ShouldBeTrue();
            ChildSpawned followUpEvent = validFollowUp.Events.ShouldHaveSingleItem().ShouldBeOfType<ChildSpawned>();
            followUpEvent.Sequence.ShouldBe(3);
            followUpEvent.Obligation.Description.ShouldBe("  Valid post-historical child  ");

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
