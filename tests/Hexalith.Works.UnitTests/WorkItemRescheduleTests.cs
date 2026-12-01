using System.Text.Json;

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

public sealed class WorkItemRescheduleTests
{
    private static readonly TenantId Tenant = new("tenant-alpha");
    private static readonly WorkItemId Item = new("work-001");

    [Fact]
    public void Reschedule_with_priority_and_due_date_replaces_schedule_without_changing_status()
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.Assigned, Tenant, Item);
        long sequenceBefore = state.Sequence;
        var schedule = new WorkItemSchedule(Priority.High, new DateOnly(2026, 7, 15));

        DomainResult result = WorkItemAggregate.Handle(new RescheduleWorkItem(Tenant, Item, schedule, "deadline moved"), state);

        result.IsSuccess.ShouldBeTrue();
        WorkItemRescheduled rescheduled = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemRescheduled>();
        rescheduled.AggregateId.ShouldBe(Item.Value);
        rescheduled.Sequence.ShouldBe(sequenceBefore + 1);
        rescheduled.Schedule.ShouldBe(schedule);
        rescheduled.Note.ShouldBe("deadline moved");

        state.Apply(rescheduled);
        state.Schedule.ShouldBe(schedule);
        state.Status.ShouldBe(WorkItemStatus.Assigned);
        state.Sequence.ShouldBe(sequenceBefore + 1);
    }

    [Fact]
    public void Reschedule_with_empty_schedule_is_accepted_as_sorts_last_fact()
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.Created, Tenant, Item);
        var schedule = new WorkItemSchedule();

        DomainResult result = WorkItemAggregate.Handle(new RescheduleWorkItem(Tenant, Item, schedule), state);

        result.IsSuccess.ShouldBeTrue();
        WorkItemRescheduled rescheduled = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemRescheduled>();

        state.Apply(rescheduled);
        state.Schedule.ShouldNotBeNull().Priority.ShouldBeNull();
        state.Schedule.ShouldNotBeNull().DueDate.ShouldBeNull();
        state.Status.ShouldBe(WorkItemStatus.Created);
    }

    [Fact]
    public void Reschedule_with_empty_schedule_clears_a_previously_set_schedule_whole()
    {
        // D3: reschedule carries the desired end-state and Apply does `Schedule = e.Schedule`. Replacing a
        // fully-populated schedule with an empty one must clear BOTH fields — proving whole-replacement
        // rather than the rejected per-field-patch alternative (where null would mean "leave unchanged").
        var state = new WorkItemState();
        state.Apply(new WorkItemCreated(
            Item.Value,
            1,
            Tenant,
            Item,
            new Obligation("Reschedule clear"),
            null,
            new WorkItemSchedule(Priority.Critical, new DateOnly(2026, 8, 1))));
        state.Schedule.ShouldNotBeNull().Priority.ShouldBe(Priority.Critical);

        DomainResult result = WorkItemAggregate.Handle(new RescheduleWorkItem(Tenant, Item, new WorkItemSchedule()), state);

        result.IsSuccess.ShouldBeTrue();
        WorkItemRescheduled rescheduled = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemRescheduled>();

        state.Apply(rescheduled);
        state.Schedule.ShouldNotBeNull().Priority.ShouldBeNull();
        state.Schedule.ShouldNotBeNull().DueDate.ShouldBeNull();
        state.Status.ShouldBe(WorkItemStatus.Created);
    }

    [Fact]
    public void Reschedule_with_only_a_due_date_is_accepted_and_replayed()
    {
        // AC #3/#4 partial schedule: a due date without a priority is valid (the inverse partial — a
        // priority with no due date — is already exercised by the live-status theory). Both fields stay
        // independently nullable; a missing priority is never coerced into a default band.
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.InProgress, Tenant, Item);
        long sequenceBefore = state.Sequence;
        var schedule = new WorkItemSchedule(DueDate: new DateOnly(2026, 9, 30));

        DomainResult result = WorkItemAggregate.Handle(new RescheduleWorkItem(Tenant, Item, schedule), state);

        result.IsSuccess.ShouldBeTrue();
        WorkItemRescheduled rescheduled = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemRescheduled>();

        state.Apply(rescheduled);
        state.Schedule.ShouldNotBeNull().Priority.ShouldBeNull();
        state.Schedule.ShouldNotBeNull().DueDate.ShouldBe(new DateOnly(2026, 9, 30));
        state.Status.ShouldBe(WorkItemStatus.InProgress);
        state.Sequence.ShouldBe(sequenceBefore + 1);
    }

    [Theory]
    [InlineData(WorkItemStatus.Created)]
    [InlineData(WorkItemStatus.Assigned)]
    [InlineData(WorkItemStatus.Queued)]
    [InlineData(WorkItemStatus.InProgress)]
    [InlineData(WorkItemStatus.Suspended)]
    public void Reschedule_from_each_live_status_is_accepted_without_changing_status(WorkItemStatus status)
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(status, Tenant, Item);
        long sequenceBefore = state.Sequence;
        var schedule = new WorkItemSchedule(Priority.Low);

        DomainResult result = WorkItemAggregate.Handle(new RescheduleWorkItem(Tenant, Item, schedule), state);

        result.IsSuccess.ShouldBeTrue();
        WorkItemRescheduled rescheduled = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemRescheduled>();
        state.Apply(rescheduled);
        state.Status.ShouldBe(status);
        state.Sequence.ShouldBe(sequenceBefore + 1);
        state.Schedule.ShouldBe(schedule);
    }

    [Theory]
    [InlineData(WorkItemStatus.Unknown)]
    [InlineData(WorkItemStatus.Completed)]
    [InlineData(WorkItemStatus.Cancelled)]
    [InlineData(WorkItemStatus.Rejected)]
    [InlineData(WorkItemStatus.Expired)]
    public void Reschedule_from_terminal_or_unknown_status_is_rejected_as_illegal_transition(WorkItemStatus status)
    {
        WorkItemState? state = status == WorkItemStatus.Unknown
            ? null
            : WorkItemStateBuilder.InStatus(status, Tenant, Item);
        long sequenceBefore = state?.Sequence ?? 0;

        DomainResult result = WorkItemAggregate.Handle(new RescheduleWorkItem(Tenant, Item, new WorkItemSchedule(Priority.Normal)), state);

        result.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.FromStatus.ShouldBe(status);
        rejection.AttemptedAct.ShouldBe(nameof(RescheduleWorkItem));
        (state?.Sequence ?? 0).ShouldBe(sequenceBefore);
    }

    [Theory]
    [MemberData(nameof(ValidActNotes))]
    public void Reschedule_admits_valid_notes_verbatim_without_trimming(string? note)
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.Assigned, Tenant, Item);
        long sequenceBefore = state.Sequence;
        var schedule = new WorkItemSchedule(Priority.High, new DateOnly(2026, 7, 15));

        DomainResult result = WorkItemAggregate.Handle(new RescheduleWorkItem(Tenant, Item, schedule, note), state);

        result.IsSuccess.ShouldBeTrue();
        WorkItemRescheduled rescheduled = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemRescheduled>();
        rescheduled.Note.ShouldBe(note);
        rescheduled.Sequence.ShouldBe(sequenceBefore + 1);
    }

    [Theory]
    [InlineData(WorkItemStatus.Created, false, false)]
    [InlineData(WorkItemStatus.Assigned, true, false)]
    [InlineData(WorkItemStatus.Queued, false, true)]
    [InlineData(WorkItemStatus.InProgress, false, false)]
    [InlineData(WorkItemStatus.Suspended, true, false)]
    public void Reschedule_rejects_over_limit_note_on_live_statuses_without_mutation_ordinals_or_echo(
        WorkItemStatus status,
        bool whitespacePadded,
        bool whitespaceOnly)
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(status, Tenant, Item);
        long sequenceBefore = state.Sequence;
        WorkItemSchedule? scheduleBefore = state.Schedule;
        const string sentinel = "RESCHEDULE-SECRET-NOTE";
        string overLimitNote = whitespaceOnly
            ? new string(' ', WorkItemActNotePolicy.MaxLength + 1)
            : whitespacePadded
                ? " " + sentinel + new string('s', WorkItemActNotePolicy.MaxLength - 1 - sentinel.Length) + " "
                : sentinel + new string('s', WorkItemActNotePolicy.MaxLength + 1 - sentinel.Length);
        overLimitNote.Length.ShouldBe(WorkItemActNotePolicy.MaxLength + 1);

        DomainResult result = WorkItemAggregate.Handle(
            new RescheduleWorkItem(Tenant, Item, new WorkItemSchedule(Priority.Critical), overLimitNote),
            state);

        result.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.TenantId.ShouldBe(Tenant);
        rejection.WorkItemId.ShouldBe(Item);
        rejection.FromStatus.ShouldBe(status);
        rejection.AttemptedAct.ShouldBe(nameof(RescheduleWorkItem));
        result.Events.OfType<WorkItemRescheduled>().ShouldBeEmpty();
        state.Status.ShouldBe(status);
        state.Schedule.ShouldBe(scheduleBefore);
        state.Sequence.ShouldBe(sequenceBefore);
        if (!whitespaceOnly)
        {
            JsonSerializer.Serialize(rejection).ShouldNotContain(sentinel, Case.Insensitive);
        }
    }

    [Fact]
    public void Reschedule_over_limit_note_at_max_sequence_rejects_without_consuming_ordinals_or_throwing()
    {
        var state = new WorkItemState();
        state.Apply(new WorkItemCreated(Item.Value, 1, Tenant, Item, new Obligation("Reschedule max seq")));
        state.Apply(new WorkItemAssigned(Item.Value, long.MaxValue, Tenant, Item, WorkItemStateBuilder.DefaultBinding()));
        string overLimitNote = new string('s', WorkItemActNotePolicy.MaxLength + 1);

        DomainResult result = WorkItemAggregate.Handle(
            new RescheduleWorkItem(Tenant, Item, null!, overLimitNote),
            state);

        result.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.FromStatus.ShouldBe(WorkItemStatus.Assigned);
        rejection.AttemptedAct.ShouldBe(nameof(RescheduleWorkItem));
        state.Sequence.ShouldBe(long.MaxValue);

        Should.Throw<ArgumentNullException>(() => WorkItemAggregate.Handle(new RescheduleWorkItem(Tenant, Item, null!), state))
            .ParamName.ShouldBe("command.Schedule");
    }

    [Theory]
    [InlineData(WorkItemStatus.Unknown)]
    [InlineData(WorkItemStatus.Completed)]
    [InlineData(WorkItemStatus.Cancelled)]
    [InlineData(WorkItemStatus.Rejected)]
    [InlineData(WorkItemStatus.Expired)]
    public void Reschedule_status_rejection_precedes_over_limit_note_and_payload_validation(WorkItemStatus status)
    {
        WorkItemState? state = status == WorkItemStatus.Unknown
            ? null
            : WorkItemStateBuilder.InStatus(status, Tenant, Item);
        long sequenceBefore = state?.Sequence ?? 0;
        const string sentinel = "STATUS-PRECEDENCE-RESCHEDULE-SECRET";
        string overLimitNote = sentinel + new string('x', WorkItemActNotePolicy.MaxLength + 1 - sentinel.Length);

        WorkItemSchedule[] schedules = [new WorkItemSchedule(Priority.Normal), null!];
        foreach (WorkItemSchedule schedule in schedules)
        {
            DomainResult result = WorkItemAggregate.Handle(
                new RescheduleWorkItem(Tenant, Item, schedule, overLimitNote),
                state);

            result.IsRejection.ShouldBeTrue();
            WorkItemTransitionRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemTransitionRejected>();
            rejection.FromStatus.ShouldBe(status);
            rejection.AttemptedAct.ShouldBe(nameof(RescheduleWorkItem));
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
}
