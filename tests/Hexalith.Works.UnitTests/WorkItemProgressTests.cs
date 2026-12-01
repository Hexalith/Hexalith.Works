using System.Text.Json;

using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.Events.Rejections;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Server.Aggregates;
using Hexalith.Works.Testing;
using Shouldly;

namespace Hexalith.Works.UnitTests;

public sealed class WorkItemProgressTests
{
    private static readonly TenantId Tenant = new("tenant-alpha");
    private static readonly WorkItemId Item = new("work-001");
    private static readonly Unit Hour = new("hour");
    private static readonly AwaitCondition ResumeSignal = WorkItemStateBuilder.DefaultAwaitCondition();

    [Fact]
    public void ReportProgress_with_positive_delta_reduces_remaining_and_advances_sequence()
    {
        WorkItemState state = EstimatedInProgress();
        long sequenceBefore = state.Sequence;

        DomainResult result = WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, 3m, Hour, "first pass"), state);

        result.IsSuccess.ShouldBeTrue();
        ProgressReported reported = result.Events.ShouldHaveSingleItem().ShouldBeOfType<ProgressReported>();
        reported.AggregateId.ShouldBe(Item.Value);
        reported.Sequence.ShouldBe(sequenceBefore + 1);
        reported.DoneDelta.ShouldBe(3m);
        reported.Unit.ShouldBe(Hour);
        reported.Note.ShouldBe("first pass");

        state.Apply(reported);
        state.InitialEffort.ShouldNotBeNull().Done.ShouldBe(3m);
        state.Remaining.ShouldBe(5m);
        state.Status.ShouldBe(WorkItemStatus.InProgress);
        state.Sequence.ShouldBe(sequenceBefore + 1);
    }

    [Fact]
    public void ReportProgress_over_progress_clamps_remaining_to_zero_and_completes_in_order()
    {
        WorkItemState state = EstimatedInProgress(estimated: 8m, done: 6m);
        long sequenceBefore = state.Sequence;

        DomainResult result = WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, 7m, Hour), state);

        result.IsSuccess.ShouldBeTrue();
        result.Events.Count.ShouldBe(2);
        ProgressReported reported = result.Events[0].ShouldBeOfType<ProgressReported>();
        WorkItemCompleted completed = result.Events[1].ShouldBeOfType<WorkItemCompleted>();
        reported.Sequence.ShouldBe(sequenceBefore + 1);
        completed.Sequence.ShouldBe(sequenceBefore + 2);

        state.Apply(reported);
        state.Apply(completed);

        state.InitialEffort.ShouldNotBeNull().Done.ShouldBe(8m);
        state.Remaining.ShouldBe(0m);
        state.Status.ShouldBe(WorkItemStatus.Completed);
        state.Sequence.ShouldBe(sequenceBefore + 2);
    }

    [Theory]
    [InlineData(10, true, 10)]
    [InlineData(4, false, 7)]
    [InlineData(4, true, 7)]
    public void CompletingProgressPreservesRawDeltaAndSaturatesOnReplay(int estimated, bool useMaximumDelta, int expectedDone)
    {
        WorkItemState state = EstimatedInProgress(estimated, done: 7m);
        decimal delta = useMaximumDelta ? decimal.MaxValue : 1m;

        DomainResult result = WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, delta, Hour), state);

        result.IsSuccess.ShouldBeTrue();
        result.Events.Count.ShouldBe(2);
        ProgressReported reported = result.Events[0].ShouldBeOfType<ProgressReported>();
        reported.DoneDelta.ShouldBe(delta);
        reported.Sequence.ShouldBe(4);
        WorkItemCompleted completed = result.Events[1].ShouldBeOfType<WorkItemCompleted>();
        completed.Sequence.ShouldBe(5);

        state.Apply(reported);
        state.Apply(completed);
        state.InitialEffort.ShouldBe(new WorkItemEffort(estimated, Hour, expectedDone));
        state.Remaining.ShouldBe(0m);
        state.Status.ShouldBe(WorkItemStatus.Completed);
        state.Sequence.ShouldBe(5);
    }

    [Fact]
    public void ProgressBelowRemainingUsesLastOrdinalAndPreservesExactDoneAtMaximumEstimate()
    {
        WorkItemState state = EstimatedInProgress(decimal.MaxValue, done: 7m, sequence: long.MaxValue - 1);
        decimal delta = decimal.MaxValue - 8m;

        DomainResult result = WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, delta, Hour), state);

        result.IsSuccess.ShouldBeTrue();
        ProgressReported reported = result.Events.ShouldHaveSingleItem().ShouldBeOfType<ProgressReported>();
        reported.DoneDelta.ShouldBe(delta);
        reported.Sequence.ShouldBe(long.MaxValue);

        state.Apply(reported);
        state.InitialEffort.ShouldBe(new WorkItemEffort(decimal.MaxValue, Hour, decimal.MaxValue - 1m));
        state.Remaining.ShouldBe(1m);
        state.Status.ShouldBe(WorkItemStatus.InProgress);
        state.Sequence.ShouldBe(long.MaxValue);
    }

    [Fact]
    public void CompletingProgressUsesBothRemainingOrdinals()
    {
        WorkItemState state = EstimatedInProgress(sequence: long.MaxValue - 2);

        DomainResult result = WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, 8m, Hour), state);

        result.IsSuccess.ShouldBeTrue();
        result.Events.Count.ShouldBe(2);
        ProgressReported reported = result.Events[0].ShouldBeOfType<ProgressReported>();
        reported.Sequence.ShouldBe(long.MaxValue - 1);
        WorkItemCompleted completed = result.Events[1].ShouldBeOfType<WorkItemCompleted>();
        completed.Sequence.ShouldBe(long.MaxValue);

        state.Apply(reported);
        state.Apply(completed);
        state.Status.ShouldBe(WorkItemStatus.Completed);
        state.Sequence.ShouldBe(long.MaxValue);
    }

    [Theory]
    [InlineData(long.MaxValue, 1)]
    [InlineData(long.MaxValue - 1, 8)]
    [InlineData(long.MaxValue, 8)]
    public void ProgressWithInsufficientOrdinalsThrowsWithoutChangingState(long sequence, int delta)
    {
        WorkItemState state = EstimatedInProgress(sequence: sequence);

        OverflowException error = Should.Throw<OverflowException>(() => WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, delta, Hour), state));

        error.Message.ShouldBe("Work item event ordinals are exhausted.");

        state.Sequence.ShouldBe(sequence);
        state.Status.ShouldBe(WorkItemStatus.InProgress);
        state.InitialEffort.ShouldBe(new WorkItemEffort(8m, Hour));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OverrunProgressWithOneOrdinalRemainingThrowsWithoutChangingState(bool useMaximumDelta)
    {
        const long sequence = long.MaxValue - 1;
        WorkItemState state = EstimatedInProgress(estimated: 4m, done: 7m, sequence: sequence);
        decimal delta = useMaximumDelta ? decimal.MaxValue : 1m;

        OverflowException error = Should.Throw<OverflowException>(() => WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, delta, Hour), state));

        error.Message.ShouldBe("Work item event ordinals are exhausted.");
        state.Sequence.ShouldBe(sequence);
        state.Status.ShouldBe(WorkItemStatus.InProgress);
        state.InitialEffort.ShouldBe(new WorkItemEffort(4m, Hour, 7m));
        state.Remaining.ShouldBe(0m);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public void ReportProgress_with_non_positive_delta_returns_progress_rejection_and_leaves_state_unchanged(int delta)
    {
        WorkItemState state = EstimatedInProgress();
        long sequenceBefore = state.Sequence;
        decimal remainingBefore = state.Remaining.ShouldNotBeNull();

        DomainResult result = WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, delta, Hour), state);

        result.IsRejection.ShouldBeTrue();
        WorkItemProgressRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemProgressRejected>();
        rejection.Reason.ShouldBe("Done delta must be positive.");
        state.Sequence.ShouldBe(sequenceBefore);
        state.Remaining.ShouldBe(remainingBefore);
        state.Status.ShouldBe(WorkItemStatus.InProgress);
    }

    [Fact]
    public void ReportProgress_with_unit_mismatch_returns_progress_rejection_and_leaves_state_unchanged()
    {
        WorkItemState state = EstimatedInProgress();
        long sequenceBefore = state.Sequence;

        DomainResult result = WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, 1m, new Unit("point")), state);

        result.IsRejection.ShouldBeTrue();
        WorkItemProgressRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemProgressRejected>();
        rejection.Reason.ShouldBe("Progress unit must match the established effort unit.");
        result.Events.OfType<ProgressReported>().ShouldBeEmpty();
        state.Sequence.ShouldBe(sequenceBefore);
        state.Remaining.ShouldBe(8m);
    }

    [Fact]
    public void ReportProgress_without_estimated_effort_is_rejected_and_does_not_complete()
    {
        WorkItemState state = UnestimatedInProgress();
        long sequenceBefore = state.Sequence;

        DomainResult result = WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, 8m, Hour), state);

        result.IsRejection.ShouldBeTrue();
        result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemProgressRejected>();
        state.Status.ShouldBe(WorkItemStatus.InProgress);
        state.Remaining.ShouldBeNull();
        state.Sequence.ShouldBe(sequenceBefore);
    }

    [Theory]
    [InlineData(WorkItemStatus.Unknown)]
    [InlineData(WorkItemStatus.Created)]
    [InlineData(WorkItemStatus.Assigned)]
    [InlineData(WorkItemStatus.Queued)]
    [InlineData(WorkItemStatus.Suspended)]
    [InlineData(WorkItemStatus.Completed)]
    [InlineData(WorkItemStatus.Cancelled)]
    [InlineData(WorkItemStatus.Rejected)]
    [InlineData(WorkItemStatus.Expired)]
    public void ReportProgress_outside_in_progress_is_rejected_as_illegal_transition(WorkItemStatus status)
    {
        WorkItemState? state = status == WorkItemStatus.Unknown
            ? null
            : WorkItemStateBuilder.InStatus(status, Tenant, Item);

        DomainResult result = WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, 1m, Hour), state);

        result.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.FromStatus.ShouldBe(status);
        rejection.AttemptedAct.ShouldBe(nameof(ReportProgress));
    }

    [Fact]
    public void Explicit_complete_still_completes_unestimated_in_progress_and_suspended_items()
    {
        WorkItemState inProgress = UnestimatedInProgress();
        WorkItemCompleted inProgressCompleted = WorkItemAggregate.Handle(new CompleteWorkItem(Tenant, Item), inProgress)
            .Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemCompleted>();
        inProgress.Apply(inProgressCompleted);
        inProgress.Status.ShouldBe(WorkItemStatus.Completed);
        inProgress.Remaining.ShouldBeNull();

        WorkItemState suspended = WorkItemStateBuilder.InStatus(WorkItemStatus.Suspended, Tenant, Item);
        WorkItemCompleted suspendedCompleted = WorkItemAggregate.Handle(new CompleteWorkItem(Tenant, Item), suspended)
            .Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemCompleted>();
        suspended.Apply(suspendedCompleted);
        suspended.Status.ShouldBe(WorkItemStatus.Completed);
        suspended.Remaining.ShouldBeNull();
    }

    [Fact]
    public void WorkItemEffort_report_clamps_done_to_estimated()
    {
        var effort = new WorkItemEffort(8m, Hour, 7m);

        WorkItemEffort reported = effort.Report(5m);

        reported.Done.ShouldBe(8m);
        reported.Remaining.ShouldBe(0m);
    }

    [Fact]
    public void ReportProgress_applied_repeatedly_accumulates_done_and_burns_down_remaining()
    {
        // AC #2: progress "burns down as a fact" — each accepted report appends a ProgressReported at the
        // next sequence, and the replayed Done/Remaining accumulate across reports without completing early.
        WorkItemState state = EstimatedInProgress(estimated: 8m);
        long sequenceBefore = state.Sequence;

        ProgressReported first = WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, 3m, Hour, "first pass"), state)
            .Events.ShouldHaveSingleItem().ShouldBeOfType<ProgressReported>();
        first.Sequence.ShouldBe(sequenceBefore + 1);
        state.Apply(first);
        state.InitialEffort.ShouldNotBeNull().Done.ShouldBe(3m);
        state.Remaining.ShouldBe(5m);

        // A second report on the burned-down state must continue the stream, not restart it, and must not
        // auto-complete while Remaining stays positive (single event, no WorkItemCompleted).
        DomainResult secondResult = WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, 2m, Hour), state);
        ProgressReported second = secondResult.Events.ShouldHaveSingleItem().ShouldBeOfType<ProgressReported>();
        second.Sequence.ShouldBe(sequenceBefore + 2);
        second.DoneDelta.ShouldBe(2m);
        second.Note.ShouldBeNull();
        state.Apply(second);

        state.InitialEffort.ShouldNotBeNull().Done.ShouldBe(5m);
        state.Remaining.ShouldBe(3m);
        state.Status.ShouldBe(WorkItemStatus.InProgress);
        state.Sequence.ShouldBe(sequenceBefore + 2);
    }

    [Fact]
    public void ReportProgress_with_delta_exactly_equal_to_remaining_completes_in_order()
    {
        // AC #3 boundary: a delta that lands Remaining exactly on zero (not over) still completes
        // synchronously, emitting ProgressReported then WorkItemCompleted in order.
        WorkItemState state = EstimatedInProgress(estimated: 8m, done: 5m);
        long sequenceBefore = state.Sequence;

        DomainResult result = WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, 3m, Hour), state);

        result.IsSuccess.ShouldBeTrue();
        result.Events.Count.ShouldBe(2);
        ProgressReported reported = result.Events[0].ShouldBeOfType<ProgressReported>();
        WorkItemCompleted completed = result.Events[1].ShouldBeOfType<WorkItemCompleted>();
        reported.DoneDelta.ShouldBe(3m);
        reported.Sequence.ShouldBe(sequenceBefore + 1);
        completed.Sequence.ShouldBe(sequenceBefore + 2);

        state.Apply(reported);
        state.Apply(completed);

        state.InitialEffort.ShouldNotBeNull().Done.ShouldBe(8m);
        state.Remaining.ShouldBe(0m);
        state.Status.ShouldBe(WorkItemStatus.Completed);
        state.Sequence.ShouldBe(sequenceBefore + 2);
    }

    [Theory]
    [InlineData(nameof(ReportProgress), nameof(ReportProgress))]
    [InlineData(nameof(AssignWorkItem), "Assign")]
    [InlineData(nameof(RescheduleWorkItem), nameof(RescheduleWorkItem))]
    [InlineData(nameof(SuspendWorkItem), "Suspend")]
    public void Progress_driven_completion_rejects_later_non_idempotent_terminal_commands(string commandName, string expectedAct)
    {
        WorkItemState state = EstimatedInProgress(estimated: 8m, done: 5m);
        DomainResult completion = WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, 3m, Hour), state);
        state.Apply(completion.Events[0].ShouldBeOfType<ProgressReported>());
        state.Apply(completion.Events[1].ShouldBeOfType<WorkItemCompleted>());
        long sequenceAfterCompletion = state.Sequence;

        DomainResult result = InvokeNamed(commandName, state);

        result.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.FromStatus.ShouldBe(WorkItemStatus.Completed);
        rejection.AttemptedAct.ShouldBe(expectedAct);
        state.Status.ShouldBe(WorkItemStatus.Completed);
        state.Sequence.ShouldBe(sequenceAfterCompletion);
    }

    [Fact]
    public void Progress_driven_completion_noops_only_exact_duplicate_complete()
    {
        WorkItemState state = EstimatedInProgress(estimated: 8m, done: 5m);
        DomainResult completion = WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, 3m, Hour), state);
        state.Apply(completion.Events[0].ShouldBeOfType<ProgressReported>());
        state.Apply(completion.Events[1].ShouldBeOfType<WorkItemCompleted>());
        long sequenceAfterCompletion = state.Sequence;

        DomainResult duplicateComplete = WorkItemAggregate.Handle(new CompleteWorkItem(Tenant, Item), state);

        duplicateComplete.IsNoOp.ShouldBeTrue();
        duplicateComplete.Events.ShouldBeEmpty();
        state.Status.ShouldBe(WorkItemStatus.Completed);
        state.Sequence.ShouldBe(sequenceAfterCompletion);
    }

    [Theory]
    [MemberData(nameof(ValidActNotes))]
    public void ReportProgress_admits_valid_notes_verbatim_without_trimming(string? note)
    {
        WorkItemState state = EstimatedInProgress();
        long sequenceBefore = state.Sequence;

        DomainResult result = WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, 2m, Hour, note), state);

        result.IsSuccess.ShouldBeTrue();
        ProgressReported reported = result.Events.ShouldHaveSingleItem().ShouldBeOfType<ProgressReported>();
        reported.Note.ShouldBe(note);
        reported.Sequence.ShouldBe(sequenceBefore + 1);
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void ReportProgressRejectsOverLimitNoteWithoutMutationOrdinalsOrEcho(
        bool whitespacePadded, bool whitespaceOnly, bool validUnit)
    {
        const long sequence = long.MaxValue - 2;
        WorkItemState state = EstimatedInProgress(done: 7m, sequence: sequence);
        var completingCommand = new ReportProgress(Tenant, Item, 1m, Hour);
        WorkItemAggregate.Handle(completingCommand, state).Events.Last().ShouldBeOfType<WorkItemCompleted>();

        const string sentinel = "PROGRESS-SECRET-NOTE";
        string overLimitNote = whitespaceOnly
            ? new string(' ', WorkItemActNotePolicy.MaxLength + 1)
            : whitespacePadded
                ? " " + sentinel + new string('p', WorkItemActNotePolicy.MaxLength - 1 - sentinel.Length) + " "
                : sentinel + new string('p', WorkItemActNotePolicy.MaxLength + 1 - sentinel.Length);
        overLimitNote.Length.ShouldBe(WorkItemActNotePolicy.MaxLength + 1);

        var overLimitCommand = completingCommand with { Note = overLimitNote, Unit = validUnit ? Hour : null! };
        DomainResult result = WorkItemAggregate.Handle(overLimitCommand, state);

        result.IsRejection.ShouldBeTrue();
        WorkItemProgressRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemProgressRejected>();
        rejection.TenantId.ShouldBe(Tenant);
        rejection.WorkItemId.ShouldBe(Item);
        rejection.Reason.ShouldBe(WorkItemActNotePolicy.TooLongReason);
        result.Events.OfType<ProgressReported>().ShouldBeEmpty();
        result.Events.OfType<WorkItemCompleted>().ShouldBeEmpty();
        state.Sequence.ShouldBe(sequence);
        state.InitialEffort.ShouldBe(new WorkItemEffort(8m, Hour, 7m));
        state.Status.ShouldBe(WorkItemStatus.InProgress);
        if (!whitespaceOnly)
        {
            rejection.Reason.ShouldNotContain(sentinel, Case.Insensitive);
            JsonSerializer.Serialize(rejection).ShouldNotContain(sentinel, Case.Insensitive);
        }

        Should.Throw<ArgumentNullException>(() => WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, 1m, null!), state))
            .ParamName.ShouldBe("command.Unit");
    }

    [Theory]
    [InlineData(0, true, "hour")]
    [InlineData(-1, true, "hour")]
    [InlineData(1, false, "hour")]
    [InlineData(1, true, "day")]
    public void ReportProgress_over_limit_note_rejection_precedes_other_payload_refusals(int doneDelta, bool estimated, string unit)
    {
        WorkItemState state = estimated ? EstimatedInProgress() : UnestimatedInProgress();
        var command = new ReportProgress(Tenant, Item, doneDelta, new Unit(unit));
        WorkItemAggregate.Handle(command, state).Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemProgressRejected>()
            .Reason.ShouldNotBe(WorkItemActNotePolicy.TooLongReason);

        DomainResult result = WorkItemAggregate.Handle(
            command with { Note = new string('x', WorkItemActNotePolicy.MaxLength + 1) },
            state);

        result.IsRejection.ShouldBeTrue();
        result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemProgressRejected>()
            .Reason.ShouldBe(WorkItemActNotePolicy.TooLongReason);
    }

    [Theory]
    [InlineData(WorkItemStatus.Unknown)]
    [InlineData(WorkItemStatus.Created)]
    [InlineData(WorkItemStatus.Assigned)]
    [InlineData(WorkItemStatus.Queued)]
    [InlineData(WorkItemStatus.Suspended)]
    [InlineData(WorkItemStatus.Completed)]
    [InlineData(WorkItemStatus.Cancelled)]
    [InlineData(WorkItemStatus.Rejected)]
    [InlineData(WorkItemStatus.Expired)]
    public void ReportProgress_status_rejection_precedes_over_limit_note_and_payload_validation(WorkItemStatus status)
    {
        WorkItemState? state = status == WorkItemStatus.Unknown
            ? null
            : WorkItemStateBuilder.InStatus(status, Tenant, Item);
        long sequenceBefore = state?.Sequence ?? 0;
        const string sentinel = "STATUS-PRECEDENCE-PROGRESS-SECRET";
        string overLimitNote = sentinel + new string('x', WorkItemActNotePolicy.MaxLength + 1 - sentinel.Length);

        Unit[] units = [Hour, null!];
        foreach (Unit unit in units)
        {
            DomainResult result = WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, 1m, unit, overLimitNote), state);

            result.IsRejection.ShouldBeTrue();
            WorkItemTransitionRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemTransitionRejected>();
            rejection.FromStatus.ShouldBe(status);
            rejection.AttemptedAct.ShouldBe(nameof(ReportProgress));
            (state?.Sequence ?? 0).ShouldBe(sequenceBefore);
            JsonSerializer.Serialize(rejection).ShouldNotContain(sentinel, Case.Insensitive);
        }
    }

    public static IEnumerable<object?[]> ValidActNotes()
    {
        yield return [null];
        yield return [string.Empty];
        yield return ["   "];
        yield return [new string('a', WorkItemActNotePolicy.MaxLength)];
        yield return [" " + new string('b', WorkItemActNotePolicy.MaxLength - 2) + " "];
        yield return [new string(' ', WorkItemActNotePolicy.MaxLength)];
    }

    private static WorkItemState EstimatedInProgress(decimal estimated = 8m, decimal done = 0m, long sequence = 3)
    {
        var state = new WorkItemState();
        state.Apply(new WorkItemCreated(Item.Value, 1, Tenant, Item, new Obligation("Report progress"), new WorkItemEffort(estimated, Hour, done)));
        state.Apply(new WorkItemAssigned(Item.Value, 2, Tenant, Item, WorkItemStateBuilder.DefaultBinding()));
        state.Apply(new WorkItemClaimed(Item.Value, sequence, Tenant, Item, WorkItemStateBuilder.DefaultBinding()));
        return state;
    }

    private static WorkItemState UnestimatedInProgress()
    {
        var state = new WorkItemState();
        state.Apply(new WorkItemCreated(Item.Value, 1, Tenant, Item, new Obligation("Report progress")));
        state.Apply(new WorkItemAssigned(Item.Value, 2, Tenant, Item, WorkItemStateBuilder.DefaultBinding()));
        state.Apply(new WorkItemClaimed(Item.Value, 3, Tenant, Item, WorkItemStateBuilder.DefaultBinding()));
        return state;
    }

    private static DomainResult InvokeNamed(string commandName, WorkItemState state)
        => commandName switch
        {
            nameof(ReportProgress) => WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, 1m, Hour), state),
            nameof(AssignWorkItem) => WorkItemAggregate.Handle(new AssignWorkItem(Tenant, Item, WorkItemStateBuilder.DefaultBinding()), state),
            nameof(RescheduleWorkItem) => WorkItemAggregate.Handle(new RescheduleWorkItem(Tenant, Item, new WorkItemSchedule(Priority.Normal)), state),
            nameof(SuspendWorkItem) => WorkItemAggregate.Handle(new SuspendWorkItem(Tenant, Item, [ResumeSignal]), state),
            _ => throw new ArgumentOutOfRangeException(nameof(commandName), commandName, "Unhandled test command."),
        };
}
