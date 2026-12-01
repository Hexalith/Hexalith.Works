using System.Text.Json;

using Hexalith.EventStore.Contracts.Results;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.Events.Rejections;
using Hexalith.Works.Contracts.Models;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Projections.Models;
using Hexalith.Works.Projections.Strategies;
using Hexalith.Works.Server.Aggregates;
using Hexalith.Works.Testing;
using Shouldly;

namespace Hexalith.Works.UnitTests;

public sealed class WorkItemReEstimateTests
{
    private static readonly TenantId Tenant = new("tenant-alpha");
    private static readonly WorkItemId Item = new("work-001");
    private static readonly Unit Hour = new("hour");

    [Fact]
    public void ReEstimate_up_in_same_unit_updates_estimated_and_rederives_remaining()
    {
        WorkItemState state = EstimatedInProgress(estimated: 8m, done: 3m);
        long sequenceBefore = state.Sequence;

        DomainResult result = WorkItemAggregate.Handle(new ReEstimate(Tenant, Item, 13m, Hour, "scope grew"), state);

        result.IsSuccess.ShouldBeTrue();
        ReEstimated reEstimated = result.Events.ShouldHaveSingleItem().ShouldBeOfType<ReEstimated>();
        reEstimated.AggregateId.ShouldBe(Item.Value);
        reEstimated.Sequence.ShouldBe(sequenceBefore + 1);
        reEstimated.Estimated.ShouldBe(13m);
        reEstimated.Unit.ShouldBe(Hour);
        reEstimated.Note.ShouldBe("scope grew");

        state.Apply(reEstimated);
        state.InitialEffort.ShouldNotBeNull().Estimated.ShouldBe(13m);
        state.InitialEffort.ShouldNotBeNull().Done.ShouldBe(3m);
        state.Remaining.ShouldBe(10m);
        state.Status.ShouldBe(WorkItemStatus.InProgress);
        state.Sequence.ShouldBe(sequenceBefore + 1);
    }

    [Fact]
    public void ReEstimate_with_different_unit_returns_rejection_and_leaves_effort_unchanged()
    {
        WorkItemState state = EstimatedInProgress();
        long sequenceBefore = state.Sequence;

        DomainResult result = WorkItemAggregate.Handle(new ReEstimate(Tenant, Item, 13m, new Unit("point")), state);

        result.IsRejection.ShouldBeTrue();
        WorkItemReEstimateRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemReEstimateRejected>();
        rejection.Reason.ShouldBe("Re-estimate unit must match the established effort unit.");
        result.Events.OfType<ReEstimated>().ShouldBeEmpty();
        state.InitialEffort.ShouldNotBeNull().Estimated.ShouldBe(8m);
        state.InitialEffort.ShouldNotBeNull().Unit.ShouldBe(Hour);
        state.Sequence.ShouldBe(sequenceBefore);
    }

    [Fact]
    public void ReEstimate_with_negative_estimate_returns_rejection_and_leaves_state_unchanged()
    {
        WorkItemState state = EstimatedInProgress();
        long sequenceBefore = state.Sequence;
        decimal remainingBefore = state.Remaining.ShouldNotBeNull();

        DomainResult result = WorkItemAggregate.Handle(new ReEstimate(Tenant, Item, -1m, Hour), state);

        result.IsRejection.ShouldBeTrue();
        WorkItemReEstimateRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemReEstimateRejected>();
        rejection.Reason.ShouldBe("Estimated effort must be non-negative.");
        state.Remaining.ShouldBe(remainingBefore);
        state.Sequence.ShouldBe(sequenceBefore);
    }

    [Fact]
    public void ReEstimate_below_current_done_preserves_progress_without_completing()
    {
        WorkItemState state = EstimatedInProgress(estimated: 8m, done: 6m);
        long sequenceBefore = state.Sequence;

        DomainResult result = WorkItemAggregate.Handle(new ReEstimate(Tenant, Item, 4m, Hour), state);

        result.IsSuccess.ShouldBeTrue();
        ReEstimated reEstimated = result.Events.ShouldHaveSingleItem().ShouldBeOfType<ReEstimated>();
        reEstimated.Sequence.ShouldBe(sequenceBefore + 1);

        state.Apply(reEstimated);
        state.InitialEffort.ShouldNotBeNull().Estimated.ShouldBe(4m);
        state.InitialEffort.ShouldNotBeNull().Done.ShouldBe(6m);
        state.Remaining.ShouldBe(0m);
        state.Status.ShouldBe(WorkItemStatus.InProgress);
        state.Sequence.ShouldBe(sequenceBefore + 1);
    }

    [Fact]
    public void ReEstimate_on_unestimated_item_establishes_first_estimate_and_unit()
    {
        WorkItemState state = UnestimatedInProgress();
        long sequenceBefore = state.Sequence;

        DomainResult result = WorkItemAggregate.Handle(new ReEstimate(Tenant, Item, 5m, Hour), state);

        result.IsSuccess.ShouldBeTrue();
        ReEstimated reEstimated = result.Events.ShouldHaveSingleItem().ShouldBeOfType<ReEstimated>();

        state.Apply(reEstimated);
        state.InitialEffort.ShouldNotBeNull().Estimated.ShouldBe(5m);
        state.InitialEffort.ShouldNotBeNull().Unit.ShouldBe(Hour);
        state.InitialEffort.ShouldNotBeNull().Done.ShouldBe(0m);
        state.Remaining.ShouldBe(5m);
        state.Sequence.ShouldBe(sequenceBefore + 1);
    }

    [Fact]
    public void ReEstimate_after_establishing_first_estimate_rejects_a_different_unit_and_preserves_it()
    {
        // D2 establishes the Unit on a previously-unestimated item; AC #2 then makes that Unit immutable.
        // This is the "different Unit after the first estimate" rejection reached via the D2 establish path,
        // distinct from the created-with-effort path already covered above.
        WorkItemState state = UnestimatedInProgress();
        state.Apply(WorkItemAggregate.Handle(new ReEstimate(Tenant, Item, 5m, Hour), state)
            .Events.ShouldHaveSingleItem().ShouldBeOfType<ReEstimated>());
        long sequenceAfterEstablish = state.Sequence;

        DomainResult result = WorkItemAggregate.Handle(new ReEstimate(Tenant, Item, 9m, new Unit("point")), state);

        result.IsRejection.ShouldBeTrue();
        WorkItemReEstimateRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemReEstimateRejected>();
        rejection.Reason.ShouldBe("Re-estimate unit must match the established effort unit.");
        result.Events.OfType<ReEstimated>().ShouldBeEmpty();
        state.InitialEffort.ShouldNotBeNull().Unit.ShouldBe(Hour);
        state.InitialEffort.ShouldNotBeNull().Estimated.ShouldBe(5m);
        state.Sequence.ShouldBe(sequenceAfterEstablish);
    }

    [Fact]
    public void Replay_after_lowering_and_raising_the_estimate_preserves_aggregate_and_rollup_effort()
    {
        var state = new WorkItemState();
        var projection = new WorkItemRollUpProjection();
        var created = new WorkItemCreated(Item.Value, 1, Tenant, Item, new Obligation("Replay"), new WorkItemEffort(10m, Hour));
        ExecutorBinding binding = WorkItemStateBuilder.DefaultBinding();
        var assigned = new WorkItemAssigned(Item.Value, 2, Tenant, Item, binding);
        var claimed = new WorkItemClaimed(Item.Value, 3, Tenant, Item, binding);
        var progress = new ProgressReported(Item.Value, 4, Tenant, Item, 7m, Hour);
        state.Apply(created);
        projection.Project(new WorkItemRollUpEvent(Tenant, Item, created.Sequence, created));
        state.Apply(assigned);
        projection.Project(new WorkItemRollUpEvent(Tenant, Item, assigned.Sequence, assigned));
        state.Apply(claimed);
        projection.Project(new WorkItemRollUpEvent(Tenant, Item, claimed.Sequence, claimed));
        state.Apply(progress);
        projection.Project(new WorkItemRollUpEvent(Tenant, Item, progress.Sequence, progress));

        foreach (decimal estimate in new[] { 4m, 10m })
        {
            var changed = new ReEstimated(Item.Value, state.Sequence + 1, Tenant, Item, estimate, Hour);
            state.Apply(changed);
            projection.Project(new WorkItemRollUpEvent(Tenant, Item, changed.Sequence, changed));
            WorkItemEffort expected = new(estimate, Hour, 7m);
            state.InitialEffort.ShouldBe(expected);
            state.Status.ShouldBe(WorkItemStatus.InProgress);
            WorkItemRollUp rollUp = projection.Get(Tenant, Item).ShouldNotBeNull();
            rollUp.OwnEffort.ShouldBe(expected);
            rollUp.OwnRemaining.ShouldBe(new OwnRemaining(expected.Remaining, Hour));
        }
    }

    [Fact]
    public void Mismatched_persisted_reestimate_retains_effort_and_advances_both_replay_sequences()
    {
        var state = new WorkItemState();
        WorkItemRollUpProjection projection = new();
        WorkItemEffort establishedEffort = new(8m, Hour, 3m);
        WorkItemCreated created = new(
            Item.Value,
            1,
            Tenant,
            Item,
            new Obligation("Re-estimate work"),
            establishedEffort);
        ReEstimated mismatched = new(Item.Value, 2, Tenant, Item, 13m, new Unit("point"), "corrupted persisted fact");

        state.Apply(created);
        projection.Project(new WorkItemRollUpEvent(Tenant, Item, created.Sequence, created));
        state.Apply(mismatched);
        projection.Project(new WorkItemRollUpEvent(Tenant, Item, mismatched.Sequence, mismatched));

        WorkItemRollUp rollUp = projection.Get(Tenant, Item).ShouldNotBeNull();
        state.InitialEffort.ShouldBe(establishedEffort);
        rollUp.OwnEffort.ShouldBe(establishedEffort);
        state.Remaining.ShouldBe(establishedEffort.Remaining);
        rollUp.OwnRemaining.ShouldBe(new OwnRemaining(establishedEffort.Remaining, Hour));
        state.Sequence.ShouldBe(mismatched.Sequence);
        rollUp.LatestAcceptedSourceSequence.ShouldBe(mismatched.Sequence);
        rollUp.Degraded.ShouldBeTrue();
        rollUp.ProjectionDiagnostics.ShouldBe([
            new RollUpProjectionDiagnostic(Tenant, Item, nameof(ReEstimated), mismatched.Sequence),
        ]);
    }

    [Fact]
    public void PersistedNegativeReestimateRetainsEffortAndAdvancesAggregateAndProjectionSequences()
    {
        var state = new WorkItemState();
        WorkItemRollUpProjection projection = new();
        WorkItemEffort establishedEffort = new(8m, Hour, 3m);
        WorkItemCreated created = new(
            Item.Value,
            1,
            Tenant,
            Item,
            new Obligation("Re-estimate work"),
            establishedEffort);
        ReEstimated negative = new(Item.Value, 2, Tenant, Item, -1m, Hour, "corrupted persisted fact");

        state.Apply(created);
        projection.Project(new WorkItemRollUpEvent(Tenant, Item, created.Sequence, created));

        Should.NotThrow(() => state.Apply(negative));
        Should.NotThrow(() => projection.Project(new WorkItemRollUpEvent(Tenant, Item, negative.Sequence, negative)));

        WorkItemRollUp rollUp = projection.Get(Tenant, Item).ShouldNotBeNull();
        state.InitialEffort.ShouldBe(establishedEffort);
        rollUp.OwnEffort.ShouldBe(establishedEffort);
        state.InitialEffort.ShouldNotBeNull().Estimated.ShouldBe(8m);
        state.InitialEffort.ShouldNotBeNull().Done.ShouldBe(3m);
        state.InitialEffort.ShouldNotBeNull().Unit.ShouldBe(Hour);
        state.Remaining.ShouldBe(5m);
        rollUp.OwnRemaining.ShouldBe(new OwnRemaining(5m, Hour));
        state.Sequence.ShouldBe(negative.Sequence);
        rollUp.LatestAcceptedSourceSequence.ShouldBe(negative.Sequence);
        rollUp.Degraded.ShouldBeTrue();
        rollUp.ProjectionDiagnostics.ShouldBe([
            new RollUpProjectionDiagnostic(Tenant, Item, nameof(ReEstimated), negative.Sequence),
        ]);
    }

    [Fact]
    public void PersistedNegativeReestimateLeavesUnestimatedAggregateSequenceAligned()
    {
        WorkItemState state = UnestimatedInProgress();
        ReEstimated negative = new(Item.Value, state.Sequence + 1, Tenant, Item, -1m, Hour, "corrupted persisted fact");

        Should.NotThrow(() => state.Apply(negative));

        state.InitialEffort.ShouldBeNull();
        state.Remaining.ShouldBeNull();
        state.Sequence.ShouldBe(negative.Sequence);
    }

    [Fact]
    public void ReEstimate_to_zero_preserves_done_and_zeroes_remaining_without_completing()
    {
        // Zero is the lower boundary of the AC #1 "non-negative value": accepted, Done is preserved, and
        // even though Remaining lands on 0 the act emits ONLY ReEstimated — never WorkItemCompleted (D5).
        WorkItemState state = EstimatedInProgress(estimated: 8m, done: 6m);
        long sequenceBefore = state.Sequence;

        DomainResult result = WorkItemAggregate.Handle(new ReEstimate(Tenant, Item, 0m, Hour), state);

        result.IsSuccess.ShouldBeTrue();
        ReEstimated reEstimated = result.Events.ShouldHaveSingleItem().ShouldBeOfType<ReEstimated>();
        reEstimated.Estimated.ShouldBe(0m);
        reEstimated.Sequence.ShouldBe(sequenceBefore + 1);

        state.Apply(reEstimated);
        state.InitialEffort.ShouldNotBeNull().Estimated.ShouldBe(0m);
        state.InitialEffort.ShouldNotBeNull().Done.ShouldBe(6m);
        state.Remaining.ShouldBe(0m);
        state.Status.ShouldBe(WorkItemStatus.InProgress);
        state.Sequence.ShouldBe(sequenceBefore + 1);
    }

    [Theory]
    [InlineData(WorkItemStatus.Created)]
    [InlineData(WorkItemStatus.Assigned)]
    [InlineData(WorkItemStatus.Queued)]
    [InlineData(WorkItemStatus.InProgress)]
    [InlineData(WorkItemStatus.Suspended)]
    public void ReEstimate_is_accepted_from_every_live_status_and_preserves_status(WorkItemStatus status)
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(status, Tenant, Item);
        long sequenceBefore = state.Sequence;

        DomainResult result = WorkItemAggregate.Handle(new ReEstimate(Tenant, Item, 12m, Hour, "re-plan"), state);

        result.IsSuccess.ShouldBeTrue();
        ReEstimated reEstimated = result.Events.ShouldHaveSingleItem().ShouldBeOfType<ReEstimated>();
        reEstimated.Sequence.ShouldBe(sequenceBefore + 1);
        reEstimated.Estimated.ShouldBe(12m);
        reEstimated.Unit.ShouldBe(Hour);
        reEstimated.Note.ShouldBe("re-plan");

        state.Apply(reEstimated);
        state.Status.ShouldBe(status);
        state.InitialEffort.ShouldNotBeNull().Estimated.ShouldBe(12m);
        state.InitialEffort.ShouldNotBeNull().Unit.ShouldBe(Hour);
        state.Remaining.ShouldBe(12m);
        state.Sequence.ShouldBe(sequenceBefore + 1);
    }

    [Theory]
    [InlineData(WorkItemStatus.Unknown)]
    [InlineData(WorkItemStatus.Completed)]
    [InlineData(WorkItemStatus.Cancelled)]
    [InlineData(WorkItemStatus.Rejected)]
    [InlineData(WorkItemStatus.Expired)]
    public void ReEstimate_from_terminal_or_unknown_status_is_rejected_as_illegal_transition(WorkItemStatus status)
    {
        WorkItemState? state = status == WorkItemStatus.Unknown
            ? null
            : WorkItemStateBuilder.InStatus(status, Tenant, Item);
        long sequenceBefore = state?.Sequence ?? 0;

        DomainResult result = WorkItemAggregate.Handle(new ReEstimate(Tenant, Item, 5m, Hour), state);

        result.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.FromStatus.ShouldBe(status);
        rejection.AttemptedAct.ShouldBe(nameof(ReEstimate));
        (state?.Sequence ?? 0).ShouldBe(sequenceBefore);
    }

    [Theory]
    [InlineData(WorkItemStatus.Unknown)]
    [InlineData(WorkItemStatus.Completed)]
    [InlineData(WorkItemStatus.Cancelled)]
    [InlineData(WorkItemStatus.Rejected)]
    [InlineData(WorkItemStatus.Expired)]
    public void ReEstimate_status_rejection_precedes_negative_estimate_and_unit_mismatch_validation(WorkItemStatus status)
    {
        WorkItemState? state = status == WorkItemStatus.Unknown
            ? null
            : WorkItemStateBuilder.InStatus(status, Tenant, Item);
        long sequenceBefore = state?.Sequence ?? 0;

        DomainResult result = WorkItemAggregate.Handle(new ReEstimate(Tenant, Item, -5m, new Unit("point")), state);

        result.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.FromStatus.ShouldBe(status);
        rejection.AttemptedAct.ShouldBe(nameof(ReEstimate));
        (state?.Sequence ?? 0).ShouldBe(sequenceBefore);
    }

    [Theory]
    [InlineData(WorkItemStatus.Completed)]
    [InlineData(WorkItemStatus.Cancelled)]
    [InlineData(WorkItemStatus.Rejected)]
    [InlineData(WorkItemStatus.Expired)]
    public void ReEstimate_status_rejection_precedes_unit_mismatch_when_effort_is_established_and_estimate_is_non_negative(WorkItemStatus status)
    {
        WorkItemState state = EstimatedTerminal(status);
        long sequenceBefore = state.Sequence;

        // Non-negative estimate and established "hour" effort, but mismatched "point" unit — status rejection must win.
        DomainResult result = WorkItemAggregate.Handle(new ReEstimate(Tenant, Item, 10m, new Unit("point")), state);

        result.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.FromStatus.ShouldBe(status);
        rejection.AttemptedAct.ShouldBe(nameof(ReEstimate));
        state.Sequence.ShouldBe(sequenceBefore);
    }

    [Theory]
    [MemberData(nameof(ValidActNotes))]
    public void ReEstimate_admits_valid_notes_verbatim_without_trimming(string? note)
    {
        WorkItemState state = EstimatedInProgress();
        long sequenceBefore = state.Sequence;

        DomainResult result = WorkItemAggregate.Handle(new ReEstimate(Tenant, Item, 12m, Hour, note), state);

        result.IsSuccess.ShouldBeTrue();
        ReEstimated reEstimated = result.Events.ShouldHaveSingleItem().ShouldBeOfType<ReEstimated>();
        reEstimated.Note.ShouldBe(note);
        reEstimated.Sequence.ShouldBe(sequenceBefore + 1);
    }

    [Theory]
    [InlineData(WorkItemStatus.Created, false, false)]
    [InlineData(WorkItemStatus.Assigned, true, false)]
    [InlineData(WorkItemStatus.Queued, false, true)]
    [InlineData(WorkItemStatus.InProgress, false, false)]
    [InlineData(WorkItemStatus.Suspended, true, false)]
    public void ReEstimate_rejects_over_limit_note_on_live_statuses_without_mutation_ordinals_or_echo(
        WorkItemStatus status,
        bool whitespacePadded,
        bool whitespaceOnly)
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(status, Tenant, Item);
        long sequenceBefore = state.Sequence;
        const string sentinel = "REESTIMATE-SECRET-NOTE";
        string overLimitNote = whitespaceOnly
            ? new string(' ', WorkItemActNotePolicy.MaxLength + 1)
            : whitespacePadded
                ? " " + sentinel + new string('r', WorkItemActNotePolicy.MaxLength - 1 - sentinel.Length) + " "
                : sentinel + new string('r', WorkItemActNotePolicy.MaxLength + 1 - sentinel.Length);
        overLimitNote.Length.ShouldBe(WorkItemActNotePolicy.MaxLength + 1);

        DomainResult result = WorkItemAggregate.Handle(new ReEstimate(Tenant, Item, 12m, Hour, overLimitNote), state);

        result.IsRejection.ShouldBeTrue();
        WorkItemReEstimateRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemReEstimateRejected>();
        rejection.TenantId.ShouldBe(Tenant);
        rejection.WorkItemId.ShouldBe(Item);
        rejection.Reason.ShouldBe(WorkItemActNotePolicy.TooLongReason);
        result.Events.OfType<ReEstimated>().ShouldBeEmpty();
        state.Status.ShouldBe(status);
        state.Sequence.ShouldBe(sequenceBefore);
        if (!whitespaceOnly)
        {
            rejection.Reason.ShouldNotContain(sentinel, Case.Insensitive);
            JsonSerializer.Serialize(rejection).ShouldNotContain(sentinel, Case.Insensitive);
        }
    }

    [Theory]
    [InlineData(-1, "hour")]
    [InlineData(12, "day")]
    public void ReEstimate_over_limit_note_rejection_precedes_other_payload_refusals(int estimated, string unit)
    {
        WorkItemState state = EstimatedInProgress();
        var command = new ReEstimate(Tenant, Item, estimated, new Unit(unit));
        WorkItemAggregate.Handle(command, state).Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemReEstimateRejected>()
            .Reason.ShouldNotBe(WorkItemActNotePolicy.TooLongReason);

        DomainResult result = WorkItemAggregate.Handle(
            command with { Note = new string('x', WorkItemActNotePolicy.MaxLength + 1) },
            state);

        result.IsRejection.ShouldBeTrue();
        result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemReEstimateRejected>()
            .Reason.ShouldBe(WorkItemActNotePolicy.TooLongReason);
    }

    [Fact]
    public void ReEstimate_over_limit_note_at_max_sequence_rejects_without_consuming_ordinals_or_throwing()
    {
        var state = new WorkItemState();
        state.Apply(new WorkItemCreated(Item.Value, 1, Tenant, Item, new Obligation("Re-estimate max seq"), new WorkItemEffort(8m, Hour)));
        state.Apply(new WorkItemAssigned(Item.Value, 2, Tenant, Item, WorkItemStateBuilder.DefaultBinding()));
        state.Apply(new WorkItemClaimed(Item.Value, long.MaxValue, Tenant, Item, WorkItemStateBuilder.DefaultBinding()));
        string overLimitNote = new string('r', WorkItemActNotePolicy.MaxLength + 1);

        DomainResult result = WorkItemAggregate.Handle(new ReEstimate(Tenant, Item, 12m, null!, overLimitNote), state);

        result.IsRejection.ShouldBeTrue();
        result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemReEstimateRejected>()
            .Reason.ShouldBe(WorkItemActNotePolicy.TooLongReason);
        state.Sequence.ShouldBe(long.MaxValue);
        state.InitialEffort.ShouldBe(new WorkItemEffort(8m, Hour));

        Should.Throw<ArgumentNullException>(() => WorkItemAggregate.Handle(new ReEstimate(Tenant, Item, 12m, null!), state))
            .ParamName.ShouldBe("command.Unit");
    }

    [Theory]
    [InlineData(WorkItemStatus.Unknown)]
    [InlineData(WorkItemStatus.Completed)]
    [InlineData(WorkItemStatus.Cancelled)]
    [InlineData(WorkItemStatus.Rejected)]
    [InlineData(WorkItemStatus.Expired)]
    public void ReEstimate_status_rejection_precedes_over_limit_note_and_payload_validation(WorkItemStatus status)
    {
        WorkItemState? state = status == WorkItemStatus.Unknown
            ? null
            : WorkItemStateBuilder.InStatus(status, Tenant, Item);
        long sequenceBefore = state?.Sequence ?? 0;
        const string sentinel = "STATUS-PRECEDENCE-REESTIMATE-SECRET";
        string overLimitNote = sentinel + new string('x', WorkItemActNotePolicy.MaxLength + 1 - sentinel.Length);

        Unit[] units = [Hour, null!];
        foreach (Unit unit in units)
        {
            DomainResult result = WorkItemAggregate.Handle(new ReEstimate(Tenant, Item, 5m, unit, overLimitNote), state);

            result.IsRejection.ShouldBeTrue();
            WorkItemTransitionRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemTransitionRejected>();
            rejection.FromStatus.ShouldBe(status);
            rejection.AttemptedAct.ShouldBe(nameof(ReEstimate));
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

    private static WorkItemState EstimatedTerminal(WorkItemStatus status)
    {
        var state = new WorkItemState();
        state.Apply(new WorkItemCreated(Item.Value, 1, Tenant, Item, new Obligation("Re-estimate work"), new WorkItemEffort(8m, Hour)));
        switch (status)
        {
            case WorkItemStatus.Completed:
                state.Apply(new WorkItemAssigned(Item.Value, 2, Tenant, Item, WorkItemStateBuilder.DefaultBinding()));
                state.Apply(new WorkItemClaimed(Item.Value, 3, Tenant, Item, WorkItemStateBuilder.DefaultBinding()));
                state.Apply(new WorkItemCompleted(Item.Value, 4, Tenant, Item));
                break;
            case WorkItemStatus.Cancelled:
                state.Apply(new WorkItemCancelled(Item.Value, 2, Tenant, Item));
                break;
            case WorkItemStatus.Rejected:
                state.Apply(new WorkItemAssigned(Item.Value, 2, Tenant, Item, WorkItemStateBuilder.DefaultBinding()));
                state.Apply(new WorkItemRejected(Item.Value, 3, Tenant, Item, Requeue: false));
                break;
            case WorkItemStatus.Expired:
                state.Apply(new WorkItemExpired(Item.Value, 2, Tenant, Item));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported terminal status.");
        }

        return state;
    }

    private static WorkItemState EstimatedInProgress(decimal estimated = 8m, decimal done = 0m)
    {
        var state = new WorkItemState();
        state.Apply(new WorkItemCreated(Item.Value, 1, Tenant, Item, new Obligation("Re-estimate work"), new WorkItemEffort(estimated, Hour, done)));
        state.Apply(new WorkItemAssigned(Item.Value, 2, Tenant, Item, WorkItemStateBuilder.DefaultBinding()));
        state.Apply(new WorkItemClaimed(Item.Value, 3, Tenant, Item, WorkItemStateBuilder.DefaultBinding()));
        return state;
    }

    private static WorkItemState UnestimatedInProgress()
    {
        var state = new WorkItemState();
        state.Apply(new WorkItemCreated(Item.Value, 1, Tenant, Item, new Obligation("Re-estimate work")));
        state.Apply(new WorkItemAssigned(Item.Value, 2, Tenant, Item, WorkItemStateBuilder.DefaultBinding()));
        state.Apply(new WorkItemClaimed(Item.Value, 3, Tenant, Item, WorkItemStateBuilder.DefaultBinding()));
        return state;
    }
}
