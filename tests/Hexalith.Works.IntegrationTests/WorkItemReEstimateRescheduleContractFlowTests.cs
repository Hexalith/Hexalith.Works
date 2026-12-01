using System.Text.Json;

using Hexalith.EventStore.Client.Handlers;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.Contracts.Serialization;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.Events.Rejections;
using Hexalith.Works.Contracts.Models;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Projections.Models;
using Hexalith.Works.Projections.Strategies;
using Hexalith.Works.Recovery;
using Hexalith.Works.Server.Aggregates;
using Shouldly;

namespace Hexalith.Works.IntegrationTests;

public sealed class WorkItemReEstimateRescheduleContractFlowTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TenantId Tenant = new("tenant-alpha");
    private static readonly WorkItemId Item = new("work-001");
    private static readonly Unit Hour = new("hour");
    private static readonly ExecutorBinding Binding = new(new PartyId("party-exec"), Channel.Mcp, AuthorityLevel.Administer);

    [Fact]
    public void ReEstimate_command_to_aggregate_json_to_replay_converges_effort_without_envelope_fields()
    {
        var write = new WorkItemState();
        var replay = new WorkItemState();

        Persist(new WorkItemCreated(Item.Value, 1, Tenant, Item, new Obligation("Serialize re-estimate"), new WorkItemEffort(8m, Hour, 3m)), write, replay);
        Persist(new WorkItemAssigned(Item.Value, 2, Tenant, Item, Binding), write, replay);
        Persist(new WorkItemClaimed(Item.Value, 3, Tenant, Item, Binding), write, replay);

        var result = WorkItemAggregate.Handle(new ReEstimate(Tenant, Item, 13m, Hour, "scope grew"), write);

        result.IsSuccess.ShouldBeTrue();
        ReEstimated reEstimated = result.Events.ShouldHaveSingleItem().ShouldBeOfType<ReEstimated>();
        ReEstimated persisted = RoundTrip(reEstimated);

        write.Apply(persisted);
        replay.Apply(persisted);

        replay.InitialEffort.ShouldNotBeNull().Estimated.ShouldBe(13m);
        replay.InitialEffort.ShouldNotBeNull().Done.ShouldBe(3m);
        replay.InitialEffort.ShouldNotBeNull().Unit.ShouldBe(Hour);
        replay.Remaining.ShouldBe(10m);
        replay.Status.ShouldBe(WorkItemStatus.InProgress);
        replay.Sequence.ShouldBe(4);
        replay.Sequence.ShouldBe(write.Sequence);
    }

    [Fact]
    public void Reschedule_command_to_aggregate_json_to_replay_converges_schedule_without_envelope_fields()
    {
        var write = new WorkItemState();
        var replay = new WorkItemState();
        var schedule = new WorkItemSchedule(Priority.High, new DateOnly(2026, 7, 15));

        Persist(new WorkItemCreated(Item.Value, 1, Tenant, Item, new Obligation("Serialize reschedule")), write, replay);
        Persist(new WorkItemAssigned(Item.Value, 2, Tenant, Item, Binding), write, replay);

        var result = WorkItemAggregate.Handle(new RescheduleWorkItem(Tenant, Item, schedule, "deadline moved"), write);

        result.IsSuccess.ShouldBeTrue();
        WorkItemRescheduled rescheduled = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemRescheduled>();
        WorkItemRescheduled persisted = RoundTrip(rescheduled);

        write.Apply(persisted);
        replay.Apply(persisted);

        replay.Schedule.ShouldBe(schedule);
        replay.Schedule.ShouldNotBeNull().Priority.ShouldBe(Priority.High);
        replay.Schedule.ShouldNotBeNull().DueDate.ShouldBe(new DateOnly(2026, 7, 15));
        replay.Status.ShouldBe(WorkItemStatus.Assigned);
        replay.Sequence.ShouldBe(3);
        replay.Sequence.ShouldBe(write.Sequence);
    }

    [Fact]
    public void Overrun_and_restore_round_trips_through_json_without_clamping_or_completing()
    {
        var write = new WorkItemState();
        var replay = new WorkItemState();

        Persist(new WorkItemCreated(Item.Value, 1, Tenant, Item, new Obligation("Overrun round-trip"), new WorkItemEffort(10m, Hour)), write, replay);
        Persist(new WorkItemAssigned(Item.Value, 2, Tenant, Item, Binding), write, replay);
        Persist(new WorkItemClaimed(Item.Value, 3, Tenant, Item, Binding), write, replay);

        ProgressReported progress = RoundTrip(
            WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, 7m, Hour, "initial progress"), write)
                .Events.ShouldHaveSingleItem().ShouldBeOfType<ProgressReported>());
        Apply(write, progress);
        Apply(replay, progress);
        replay.InitialEffort.ShouldBe(new WorkItemEffort(10m, Hour, 7m));
        replay.Remaining.ShouldBe(3m);
        replay.Status.ShouldBe(WorkItemStatus.InProgress);

        DomainResult loweredResult = WorkItemAggregate.Handle(new ReEstimate(Tenant, Item, 4m, Hour, "downward"), write);
        loweredResult.IsSuccess.ShouldBeTrue();
        ReEstimated lowered = RoundTrip(loweredResult.Events.ShouldHaveSingleItem().ShouldBeOfType<ReEstimated>());
        Apply(write, lowered);
        Apply(replay, lowered);
        replay.InitialEffort.ShouldBe(new WorkItemEffort(4m, Hour, 7m));
        replay.Remaining.ShouldBe(0m);
        replay.Status.ShouldBe(WorkItemStatus.InProgress);
        replay.Sequence.ShouldBe(5);

        DomainResult restoredResult = WorkItemAggregate.Handle(new ReEstimate(Tenant, Item, 10m, Hour, "restored"), write);
        restoredResult.IsSuccess.ShouldBeTrue();
        ReEstimated restored = RoundTrip(restoredResult.Events.ShouldHaveSingleItem().ShouldBeOfType<ReEstimated>());
        Apply(write, restored);
        Apply(replay, restored);
        replay.InitialEffort.ShouldBe(new WorkItemEffort(10m, Hour, 7m));
        replay.Remaining.ShouldBe(3m);
        replay.Status.ShouldBe(WorkItemStatus.InProgress);
        replay.Sequence.ShouldBe(6);
        replay.Sequence.ShouldBe(write.Sequence);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoricalOverLimitActNotesDecodeAndReplayVerbatimAcrossAggregateAndProjectionsAsync(bool camelCase)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string longProgressNote = " " + new string('p', WorkItemActNotePolicy.MaxLength + 250) + " ";
        string longReEstimateNote = " " + new string('r', WorkItemActNotePolicy.MaxLength + 300) + " ";
        string longRescheduleNote = " " + new string('s', WorkItemActNotePolicy.MaxLength + 350) + " ";

        WorkItemCreated created = new(Item.Value, 1, Tenant, Item, new Obligation("Historical long notes"), new WorkItemEffort(10m, Hour));
        WorkItemAssigned assigned = new(Item.Value, 2, Tenant, Item, Binding);
        WorkItemClaimed claimed = new(Item.Value, 3, Tenant, Item, Binding);
        ProgressReported rawProgress = new(Item.Value, 4, Tenant, Item, 7m, Hour, longProgressNote);
        ReEstimated rawReEstimate = new(Item.Value, 5, Tenant, Item, 4m, Hour, longReEstimateNote);
        WorkItemRescheduled rawReschedule = new(Item.Value, 6, Tenant, Item, new WorkItemSchedule(Priority.High, new DateOnly(2026, 8, 1)), longRescheduleNote);

        JsonSerializerOptions? writerOptions = camelCase ? JsonOptions : null;
        byte[] progressBytes = JsonSerializer.SerializeToUtf8Bytes(rawProgress, writerOptions);
        byte[] reEstimateBytes = JsonSerializer.SerializeToUtf8Bytes(rawReEstimate, writerOptions);
        byte[] rescheduleBytes = JsonSerializer.SerializeToUtf8Bytes(rawReschedule, writerOptions);

        ProgressReported progress = WorksRecoveryEventDecoder.Decode(nameof(ProgressReported), progressBytes)
            .ShouldBeOfType<ProgressReported>();
        ReEstimated reEstimate = WorksRecoveryEventDecoder.Decode(nameof(ReEstimated), reEstimateBytes)
            .ShouldBeOfType<ReEstimated>();
        WorkItemRescheduled reschedule = WorksRecoveryEventDecoder.Decode(nameof(WorkItemRescheduled), rescheduleBytes)
            .ShouldBeOfType<WorkItemRescheduled>();

        progress.Note.ShouldBe(longProgressNote);
        reEstimate.Note.ShouldBe(longReEstimateNote);
        reschedule.Note.ShouldBe(longRescheduleNote);

        var state = new WorkItemState();
        var rollUp = new WorkItemRollUpProjection();
        var queue = new WhatsNextQueueProjection();
        IEventPayload[] history = [created, assigned, claimed, progress, reEstimate, reschedule];

        for (int index = 0; index < history.Length; index++)
        {
            IEventPayload payload = history[index];
            Apply(state, payload);
            var delivery = new WorkItemRollUpEvent(Tenant, Item, index + 1, payload);
            rollUp.Project(delivery);
            _ = queue.Project(delivery);
        }

        state.InitialEffort.ShouldBe(new WorkItemEffort(4m, Hour, 7m));
        state.Remaining.ShouldBe(0m);
        state.Schedule.ShouldBe(new WorkItemSchedule(Priority.High, new DateOnly(2026, 8, 1)));
        state.Status.ShouldBe(WorkItemStatus.InProgress);
        state.Sequence.ShouldBe(6);

        WorkItemRollUp projected = rollUp.Get(Tenant, Item).ShouldNotBeNull();
        projected.OwnEffort.ShouldBe(new WorkItemEffort(4m, Hour, 7m));
        projected.OwnRemaining.ShouldBe(new OwnRemaining(0m, Hour));
        projected.Degraded.ShouldBeFalse();
        projected.ProjectionDiagnostics.ShouldBeEmpty();
        queue.WhatsNext(Tenant).ShouldBeEmpty();

        // Replay the same historical >1,000-char stream through WorkItemEventStoreAggregate.ProcessAsync:
        // a valid follow-up command succeeds, while new over-limit note commands reject without leaking the sentinel.
        EventEnvelope[] historicalEnvelopes =
        [
            CreateEventEnvelope(Tenant.Value, Item.Value, 1, nameof(WorkItemCreated), JsonSerializer.SerializeToUtf8Bytes(created)),
            CreateEventEnvelope(Tenant.Value, Item.Value, 2, nameof(WorkItemAssigned), JsonSerializer.SerializeToUtf8Bytes(assigned)),
            CreateEventEnvelope(Tenant.Value, Item.Value, 3, nameof(WorkItemClaimed), JsonSerializer.SerializeToUtf8Bytes(claimed)),
            CreateEventEnvelope(Tenant.Value, Item.Value, 4, nameof(ProgressReported), progressBytes),
            CreateEventEnvelope(Tenant.Value, Item.Value, 5, nameof(ReEstimated), reEstimateBytes),
            CreateEventEnvelope(Tenant.Value, Item.Value, 6, nameof(WorkItemRescheduled), rescheduleBytes),
        ];
        var currentState = new DomainServiceCurrentState(
            SnapshotState: null,
            Events: historicalEnvelopes,
            LastSnapshotSequence: 0,
            CurrentSequence: 6);
        var aggregate = new WorkItemEventStoreAggregate();

        DomainResult validFollowUp = await aggregate.ProcessAsync(
            CreateCommandEnvelope(Tenant.Value, Item.Value, new ReEstimate(Tenant, Item, 10m, Hour, "valid post-historical note")),
            currentState,
            ct).ConfigureAwait(true);
        validFollowUp.IsSuccess.ShouldBeTrue();
        ReEstimated followUpEvent = validFollowUp.Events.ShouldHaveSingleItem().ShouldBeOfType<ReEstimated>();
        followUpEvent.Sequence.ShouldBe(7);
        followUpEvent.Note.ShouldBe("valid post-historical note");

        const string secretSentinel = "RUNTIME-ADAPTER-OVERLIMIT-NOTE-SECRET";
        string overLimitCommandNote = secretSentinel + new string('x', WorkItemActNotePolicy.MaxLength + 1 - secretSentinel.Length);

        DomainResult progressRejected = await aggregate.ProcessAsync(
            CreateCommandEnvelope(Tenant.Value, Item.Value, new ReportProgress(Tenant, Item, 1m, Hour, overLimitCommandNote)),
            currentState,
            ct).ConfigureAwait(true);
        progressRejected.IsRejection.ShouldBeTrue();
        WorkItemProgressRejected progressRejection = progressRejected.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemProgressRejected>();
        progressRejection.Reason.ShouldBe(WorkItemActNotePolicy.TooLongReason);
        JsonSerializer.Serialize(progressRejection).ShouldNotContain(secretSentinel, Case.Insensitive);

        DomainResult reEstimateRejected = await aggregate.ProcessAsync(
            CreateCommandEnvelope(Tenant.Value, Item.Value, new ReEstimate(Tenant, Item, 12m, Hour, overLimitCommandNote)),
            currentState,
            ct).ConfigureAwait(true);
        reEstimateRejected.IsRejection.ShouldBeTrue();
        WorkItemReEstimateRejected reEstimateRejection = reEstimateRejected.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemReEstimateRejected>();
        reEstimateRejection.Reason.ShouldBe(WorkItemActNotePolicy.TooLongReason);
        JsonSerializer.Serialize(reEstimateRejection).ShouldNotContain(secretSentinel, Case.Insensitive);

        DomainResult rescheduleRejected = await aggregate.ProcessAsync(
            CreateCommandEnvelope(Tenant.Value, Item.Value, new RescheduleWorkItem(Tenant, Item, new WorkItemSchedule(Priority.Low), overLimitCommandNote)),
            currentState,
            ct).ConfigureAwait(true);
        rescheduleRejected.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected rescheduleRejection = rescheduleRejected.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemTransitionRejected>();
        rescheduleRejection.FromStatus.ShouldBe(WorkItemStatus.InProgress);
        rescheduleRejection.AttemptedAct.ShouldBe(nameof(RescheduleWorkItem));
        JsonSerializer.Serialize(rescheduleRejection).ShouldNotContain(secretSentinel, Case.Insensitive);
    }

    [Fact]
    public async Task PreChangeMigrationFixtureContrastsClampedSnapshotAgainstRawReplayAndOverrunSnapshotRehydrationAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string fixturePath = Path.Combine(AppContext.BaseDirectory, "MigrationFixtures", "ReEstimateOverrunPreChangeStream.v1.json");
        File.Exists(fixturePath).ShouldBeTrue($"Expected checked-in migration fixture at '{fixturePath}'.");

        using JsonDocument fixture = JsonDocument.Parse(await File.ReadAllTextAsync(fixturePath, ct).ConfigureAwait(true));
        JsonElement root = fixture.RootElement;
        var tenant = new TenantId(root.GetProperty("tenantId").GetString().ShouldNotBeNull());
        var workItem = new WorkItemId(root.GetProperty("workItemId").GetString().ShouldNotBeNull());

        List<EventEnvelope> rawEnvelopes = [];
        foreach (JsonElement entry in root.GetProperty("stream").EnumerateArray())
        {
            long sequence = entry.GetProperty("sequenceNumber").GetInt64();
            string eventType = entry.GetProperty("eventTypeName").GetString().ShouldNotBeNull();
            byte[] payloadBytes = JsonSerializer.SerializeToUtf8Bytes(entry.GetProperty("payload"));
            rawEnvelopes.Add(CreateEventEnvelope(tenant.Value, workItem.Value, sequence, eventType, payloadBytes));
        }

        rawEnvelopes.Count.ShouldBe(6);
        EventEnvelope tailEvent6 = rawEnvelopes[5];
        JsonElement legacyClampedSnapshot = root.GetProperty("legacyClampedSnapshotAtSequence5").GetProperty("state").Clone();
        JsonElement postMigrationOverrunSnapshot = root.GetProperty("postMigrationOverrunSnapshotAtSequence5").GetProperty("state").Clone();

        var aggregate = new WorkItemEventStoreAggregate();
        CommandEnvelope report3 = CreateCommandEnvelope(tenant.Value, workItem.Value, new ReportProgress(tenant, workItem, 3m, Hour, "finish remaining 3h"));

        // 1. Pre-change clamped snapshot (Est=4, Done=4) + tail ReEstimate(10) leaves Remaining=6,
        //    so ReportProgress(3) does NOT complete (demonstrating lost progress if clamped snapshots are not rebuilt).
        var clampedCurrentState = new DomainServiceCurrentState(
            SnapshotState: legacyClampedSnapshot,
            Events: [tailEvent6],
            LastSnapshotSequence: 5,
            CurrentSequence: 6);
        WorkItemState clampedState = DomainStateReplay.Rehydrate<WorkItemState>(clampedCurrentState).ShouldNotBeNull();
        clampedState.InitialEffort.ShouldBe(new WorkItemEffort(10m, Hour, 4m));
        clampedState.Remaining.ShouldBe(6m);
        clampedState.Status.ShouldBe(WorkItemStatus.InProgress);
        clampedState.Sequence.ShouldBe(6);

        DomainResult fromClampedSnapshot = await aggregate.ProcessAsync(report3, clampedCurrentState, ct).ConfigureAwait(true);

        fromClampedSnapshot.IsSuccess.ShouldBeTrue();
        ProgressReported clampedProgress = fromClampedSnapshot.Events.ShouldHaveSingleItem().ShouldBeOfType<ProgressReported>();
        clampedProgress.Sequence.ShouldBe(7);

        // 2. Raw-stream replay from sequence 1 (bypassing the clamped snapshot) recovers Done=7, Remaining=3,
        //    so ReportProgress(3) emits ProgressReported + WorkItemCompleted.
        var rawCurrentState = new DomainServiceCurrentState(
            SnapshotState: null,
            Events: rawEnvelopes,
            LastSnapshotSequence: 0,
            CurrentSequence: 6);
        DomainResult fromRawStream = await aggregate.ProcessAsync(report3, rawCurrentState, ct).ConfigureAwait(true);

        fromRawStream.IsSuccess.ShouldBeTrue();
        fromRawStream.Events.Count.ShouldBe(2);
        fromRawStream.Events[0].ShouldBeOfType<ProgressReported>().Sequence.ShouldBe(7);
        fromRawStream.Events[1].ShouldBeOfType<WorkItemCompleted>().Sequence.ShouldBe(8);

        // Replaying the event actually emitted from the clamped snapshot recovers all effort, but no completion.
        WorkItemState recoveredState = DomainStateReplay.Rehydrate<WorkItemState>(rawCurrentState).ShouldNotBeNull();
        recoveredState.InitialEffort.ShouldBe(new WorkItemEffort(10m, Hour, 7m));
        recoveredState.Remaining.ShouldBe(3m);
        recoveredState.Status.ShouldBe(WorkItemStatus.InProgress);
        recoveredState.Sequence.ShouldBe(6);
        recoveredState.Apply(clampedProgress);
        recoveredState.InitialEffort.ShouldBe(new WorkItemEffort(10m, Hour, 10m));
        recoveredState.Remaining.ShouldBe(0m);
        recoveredState.Status.ShouldBe(WorkItemStatus.InProgress);
        recoveredState.Sequence.ShouldBe(7);

        // 3. Post-migration overrun snapshot (Est=4, Done=7) + tail ReEstimate(10) rehydrates Done=7 intact,
        //    matching raw-stream replay exactly.
        var overrunSnapshotOnly = new DomainServiceCurrentState(
            SnapshotState: postMigrationOverrunSnapshot,
            Events: [],
            LastSnapshotSequence: 5,
            CurrentSequence: 5);
        WorkItemState overrunStateAtSeq5 = DomainStateReplay.Rehydrate<WorkItemState>(overrunSnapshotOnly).ShouldNotBeNull();
        overrunStateAtSeq5.InitialEffort.ShouldBe(new WorkItemEffort(4m, Hour, 7m));
        overrunStateAtSeq5.Remaining.ShouldBe(0m);
        overrunStateAtSeq5.Status.ShouldBe(WorkItemStatus.InProgress);
        overrunStateAtSeq5.Sequence.ShouldBe(5);

        var overrunSnapshotWithTail = overrunSnapshotOnly with { Events = [tailEvent6], CurrentSequence = 6 };
        WorkItemState overrunStateAtSeq6 = DomainStateReplay.Rehydrate<WorkItemState>(overrunSnapshotWithTail).ShouldNotBeNull();
        overrunStateAtSeq6.InitialEffort.ShouldBe(new WorkItemEffort(10m, Hour, 7m));
        overrunStateAtSeq6.Remaining.ShouldBe(3m);
        overrunStateAtSeq6.Status.ShouldBe(WorkItemStatus.InProgress);
        overrunStateAtSeq6.Sequence.ShouldBe(6);

        DomainResult fromOverrunSnapshot = await aggregate.ProcessAsync(report3, overrunSnapshotWithTail, ct).ConfigureAwait(true);

        fromOverrunSnapshot.IsSuccess.ShouldBeTrue();
        fromOverrunSnapshot.Events.Count.ShouldBe(2);
        fromOverrunSnapshot.Events[0].ShouldBeOfType<ProgressReported>().Sequence.ShouldBe(7);
        fromOverrunSnapshot.Events[1].ShouldBeOfType<WorkItemCompleted>().Sequence.ShouldBe(8);

        // 4. Directly on the post-migration overrun snapshot at sequence 5 (Est=4, Done=7, Rem=0):
        //    (a) a non-completing command (RescheduleWorkItem) preserves Status=InProgress, Done=7, and emits zero WorkItemCompleted;
        //    (b) a positive progress report completes immediately while preserving Done=7 on replay.
        CommandEnvelope rescheduleAtOverrun = CreateCommandEnvelope(
            tenant.Value,
            workItem.Value,
            new RescheduleWorkItem(tenant, workItem, new WorkItemSchedule(Priority.High), "non-completing act on overrun"));
        DomainResult nonCompleting = await aggregate.ProcessAsync(
            rescheduleAtOverrun, overrunSnapshotOnly, ct).ConfigureAwait(true);

        nonCompleting.IsSuccess.ShouldBeTrue();
        WorkItemRescheduled rescheduledOnOverrun = nonCompleting.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemRescheduled>();
        rescheduledOnOverrun.Sequence.ShouldBe(6);
        nonCompleting.Events.OfType<WorkItemCompleted>().ShouldBeEmpty();

        overrunStateAtSeq5.Apply(rescheduledOnOverrun);
        overrunStateAtSeq5.Status.ShouldBe(WorkItemStatus.InProgress);
        overrunStateAtSeq5.InitialEffort.ShouldBe(new WorkItemEffort(4m, Hour, 7m));
        overrunStateAtSeq5.Remaining.ShouldBe(0m);
        overrunStateAtSeq5.Sequence.ShouldBe(6);

        CommandEnvelope report1AtOverrun = CreateCommandEnvelope(tenant.Value, workItem.Value, new ReportProgress(tenant, workItem, 1m, Hour));
        DomainResult overrunComplete = await aggregate.ProcessAsync(
            report1AtOverrun, overrunSnapshotOnly, ct).ConfigureAwait(true);

        overrunComplete.IsSuccess.ShouldBeTrue();
        overrunComplete.Events.Count.ShouldBe(2);
        ProgressReported overrunReported = overrunComplete.Events[0].ShouldBeOfType<ProgressReported>();
        WorkItemCompleted overrunCompleted = overrunComplete.Events[1].ShouldBeOfType<WorkItemCompleted>();
        overrunReported.Sequence.ShouldBe(6);
        overrunCompleted.Sequence.ShouldBe(7);

        WorkItemState completedFromOverrun = DomainStateReplay.Rehydrate<WorkItemState>(overrunSnapshotOnly).ShouldNotBeNull();
        completedFromOverrun.Apply(overrunReported);
        completedFromOverrun.Apply(overrunCompleted);
        completedFromOverrun.InitialEffort.ShouldBe(new WorkItemEffort(4m, Hour, 7m));
        completedFromOverrun.Remaining.ShouldBe(0m);
        completedFromOverrun.Status.ShouldBe(WorkItemStatus.Completed);
        completedFromOverrun.Sequence.ShouldBe(7);
    }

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

    private static void Persist<T>(T e, WorkItemState write, WorkItemState replay)
        where T : class, IEventPayload
    {
        T persisted = RoundTrip(e);
        Apply(write, persisted);
        Apply(replay, persisted);
    }

    private static T RoundTrip<T>(T e)
        where T : class, IEventPayload
    {
        string json = JsonSerializer.Serialize(e, JsonOptions);
        using (JsonDocument document = JsonDocument.Parse(json))
        {
            JsonElement root = document.RootElement;
            root.TryGetProperty("aggregateId", out _).ShouldBeTrue();
            root.TryGetProperty("sequence", out _).ShouldBeTrue();
            root.TryGetProperty("$type", out _).ShouldBeFalse();

            foreach (string envelopeField in WorkItemV1Catalog.EnvelopeFields)
            {
                root.TryGetProperty(envelopeField, out _).ShouldBeFalse();
            }
        }

        return JsonSerializer.Deserialize<T>(json, JsonOptions).ShouldNotBeNull();
    }

    private static void Apply(WorkItemState state, IEventPayload e)
    {
        switch (e)
        {
            case WorkItemCreated x: state.Apply(x); break;
            case WorkItemAssigned x: state.Apply(x); break;
            case WorkItemClaimed x: state.Apply(x); break;
            case ProgressReported x: state.Apply(x); break;
            case ReEstimated x: state.Apply(x); break;
            case WorkItemRescheduled x: state.Apply(x); break;
            default: throw new ArgumentOutOfRangeException(nameof(e), e.GetType().Name, "Unhandled re-estimate/reschedule event.");
        }
    }
}
