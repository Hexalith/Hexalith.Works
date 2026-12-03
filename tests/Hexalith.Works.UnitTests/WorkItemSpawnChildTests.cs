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

public sealed class WorkItemSpawnChildTests
{
    private static readonly TenantId Tenant = new("tenant-alpha");
    private static readonly WorkItemId Parent = new("parent-001");
    private static readonly WorkItemId Child = new("child-001");
    private static readonly Unit Hour = new("hour");
    private static readonly ExecutorBinding Binding =
        new(new PartyId("party-123"), Channel.Mcp, AuthorityLevel.Coordinate);

    [Fact]
    public void SpawnChild_refuses_to_spawn_its_recorded_parent_when_the_caller_omits_ancestry()
    {
        var state = new WorkItemState();
        state.Apply(new WorkItemCreated(Parent.Value, 1, Tenant, Parent, new Obligation("Parent"),
            Parent: new ParentWorkItemReference(Tenant, Child)));

        DomainResult result = WorkItemAggregate.Handle(new SpawnChild(Tenant, Parent, Child, "Child"), state);

        result.IsRejection.ShouldBeTrue();
        result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemTreeCycleRejected>().CycleWorkItemId.ShouldBe(Child);
        state.Sequence.ShouldBe(1);
    }

    [Fact]
    public void SpawnChild_from_existing_parent_emits_child_spawned_and_replays_reference_only_child()
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.Created, Tenant, Parent);
        SpawnChild command = SpawnCommand(
            initialEffort: new WorkItemEffort(8m, Hour),
            schedule: new WorkItemSchedule(Priority.High, new DateOnly(2026, 7, 15)),
            executorBinding: Binding,
            conversationCorrelationId: new ConversationCorrelationId("conversation-456"));

        DomainResult result = WorkItemAggregate.Handle(command, state);

        result.IsSuccess.ShouldBeTrue();
        result.Events.Count.ShouldBe(1);
        ChildSpawned spawned = result.Events.Single().ShouldBeOfType<ChildSpawned>();
        spawned.AggregateId.ShouldBe(Parent.Value);
        spawned.Sequence.ShouldBe(state.Sequence + 1);
        spawned.TenantId.ShouldBe(Tenant);
        spawned.WorkItemId.ShouldBe(Parent);
        spawned.ChildWorkItemId.ShouldBe(Child);
        spawned.Obligation.Description.ShouldBe("Break out child work");
        spawned.InitialEffort.ShouldBe(command.InitialEffort);
        spawned.Schedule.ShouldBe(command.Schedule);
        spawned.ExecutorBinding.ShouldBe(command.ExecutorBinding);
        spawned.ConversationCorrelationId.ShouldBe(command.ConversationCorrelationId);
        spawned.SuspendParentUntilChildCompletes.ShouldBeFalse();

        CreateWorkItem childCreate = new(
            spawned.TenantId,
            spawned.ChildWorkItemId,
            spawned.Obligation.Description,
            spawned.InitialEffort,
            spawned.Schedule,
            new ParentWorkItemReference(spawned.TenantId, spawned.WorkItemId),
            spawned.ExecutorBinding,
            spawned.ConversationCorrelationId);
        childCreate.TenantId.ShouldBe(Tenant);
        childCreate.Parent.ShouldBe(new ParentWorkItemReference(Tenant, Parent));

        state.Apply(spawned);
        state.SpawnedChildWorkItemIds.ShouldBe([Child]);
        state.Status.ShouldBe(WorkItemStatus.Created);
        state.Sequence.ShouldBe(spawned.Sequence);
    }

    [Fact]
    public void SpawnChild_with_await_intent_from_in_progress_emits_spawn_then_suspend_and_records_child_completion_condition()
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.InProgress, Tenant, Parent, Binding);
        SpawnChild command = SpawnCommand(suspendParentUntilChildCompletes: true);

        DomainResult result = WorkItemAggregate.Handle(command, state);

        result.IsSuccess.ShouldBeTrue();
        result.Events.Count.ShouldBe(2);
        ChildSpawned spawned = result.Events[0].ShouldBeOfType<ChildSpawned>();
        WorkItemSuspended suspended = result.Events[1].ShouldBeOfType<WorkItemSuspended>();

        spawned.SuspendParentUntilChildCompletes.ShouldBeTrue();
        spawned.Sequence.ShouldBe(state.Sequence + 1);
        suspended.Sequence.ShouldBe(spawned.Sequence + 1);
        suspended.AwaitConditions.ShouldBe([new AwaitCondition(Child)]);

        state.Apply(spawned);
        state.Apply(suspended);

        state.Status.ShouldBe(WorkItemStatus.Suspended);
        state.SpawnedChildWorkItemIds.ShouldBe([Child]);
        state.AwaitConditions.ShouldBe([new AwaitCondition(Child)]);
        state.Sequence.ShouldBe(suspended.Sequence);
    }

    [Fact]
    public void SpawnWithoutSuspensionUsesLastOrdinal()
    {
        WorkItemState state = InProgressAt(long.MaxValue - 1);

        DomainResult result = WorkItemAggregate.Handle(SpawnCommand(), state);

        result.IsSuccess.ShouldBeTrue();
        ChildSpawned spawned = result.Events.ShouldHaveSingleItem().ShouldBeOfType<ChildSpawned>();
        spawned.Sequence.ShouldBe(long.MaxValue);
        state.Apply(spawned);
        state.Status.ShouldBe(WorkItemStatus.InProgress);
        state.SpawnedChildWorkItemIds.ShouldBe([Child]);
        state.Sequence.ShouldBe(long.MaxValue);
    }

    [Fact]
    public void SpawnWithSuspensionUsesBothRemainingOrdinals()
    {
        WorkItemState state = InProgressAt(long.MaxValue - 2);

        DomainResult result = WorkItemAggregate.Handle(SpawnCommand(suspendParentUntilChildCompletes: true), state);

        result.IsSuccess.ShouldBeTrue();
        result.Events.Count.ShouldBe(2);
        ChildSpawned spawned = result.Events[0].ShouldBeOfType<ChildSpawned>();
        spawned.Sequence.ShouldBe(long.MaxValue - 1);
        WorkItemSuspended suspended = result.Events[1].ShouldBeOfType<WorkItemSuspended>();
        suspended.Sequence.ShouldBe(long.MaxValue);

        state.Apply(spawned);
        state.Apply(suspended);
        state.Status.ShouldBe(WorkItemStatus.Suspended);
        state.SpawnedChildWorkItemIds.ShouldBe([Child]);
        state.AwaitConditions.ShouldBe([new AwaitCondition(Child)]);
        state.Sequence.ShouldBe(long.MaxValue);
    }

    [Theory]
    [InlineData(long.MaxValue, false)]
    [InlineData(long.MaxValue - 1, true)]
    [InlineData(long.MaxValue, true)]
    public void SpawnWithInsufficientOrdinalsThrowsWithoutChangingParent(long sequence, bool suspendParent)
    {
        WorkItemState state = InProgressAt(sequence);

        OverflowException error = Should.Throw<OverflowException>(() => WorkItemAggregate.Handle(
            SpawnCommand(suspendParentUntilChildCompletes: suspendParent), state));

        error.Message.ShouldBe("Work item event ordinals are exhausted.");

        state.Sequence.ShouldBe(sequence);
        state.Status.ShouldBe(WorkItemStatus.InProgress);
        state.SpawnedChildWorkItemIds.ShouldBeEmpty();
        state.AwaitConditions.ShouldBeEmpty();
    }

    [Fact]
    public void ReportProgress_after_spawn_suspension_returns_transition_rejection()
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.InProgress, Tenant, Parent, Binding);
        DomainResult spawn = WorkItemAggregate.Handle(SpawnCommand(suspendParentUntilChildCompletes: true), state);
        foreach (IEventPayload e in spawn.Events)
        {
            ApplyEvent(state, e);
        }

        DomainResult result = WorkItemAggregate.Handle(new ReportProgress(Tenant, Parent, 1m, Hour), state);

        result.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected rejection = result.Events.Single().ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.FromStatus.ShouldBe(WorkItemStatus.Suspended);
        rejection.AttemptedAct.ShouldBe(nameof(ReportProgress));
    }

    [Theory]
    [MemberData(nameof(TreeGuardRejectionCases))]
    public void SpawnChild_tree_guard_rejections_return_rejection_only(SpawnChild command, Type rejectionType)
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.Created, Tenant, Parent);

        DomainResult result = WorkItemAggregate.Handle(command, state);

        result.IsRejection.ShouldBeTrue();
        result.IsSuccess.ShouldBeFalse();
        result.Events.Count.ShouldBe(1);
        result.Events.Single().GetType().ShouldBe(rejectionType);
    }

    [Theory]
    [InlineData(WorkItemStatus.Unknown)]
    [InlineData(WorkItemStatus.Completed)]
    [InlineData(WorkItemStatus.Cancelled)]
    [InlineData(WorkItemStatus.Rejected)]
    [InlineData(WorkItemStatus.Expired)]
    public void SpawnChild_rejects_missing_or_terminal_parent_state(WorkItemStatus status)
    {
        WorkItemState? state = status == WorkItemStatus.Unknown
            ? null
            : WorkItemStateBuilder.InStatus(status, Tenant, Parent, Binding);

        DomainResult result = WorkItemAggregate.Handle(SpawnCommand(), state);

        result.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected rejection = result.Events.Single().ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.FromStatus.ShouldBe(status);
        rejection.AttemptedAct.ShouldBe(nameof(SpawnChild));
    }

    [Theory]
    [InlineData(WorkItemStatus.Created)]
    [InlineData(WorkItemStatus.Assigned)]
    [InlineData(WorkItemStatus.Queued)]
    [InlineData(WorkItemStatus.Suspended)]
    public void SpawnChild_with_await_intent_requires_in_progress_parent(WorkItemStatus status)
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(status, Tenant, Parent, Binding);

        DomainResult result = WorkItemAggregate.Handle(SpawnCommand(suspendParentUntilChildCompletes: true), state);

        result.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected rejection = result.Events.Single().ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.FromStatus.ShouldBe(status);
        rejection.AttemptedAct.ShouldBe(nameof(SpawnChild));
    }

    [Fact]
    public void SpawnChild_replay_reconstructs_sequence_status_child_reference_and_await_condition_deterministically()
    {
        WorkItemState write = WorkItemStateBuilder.InStatus(WorkItemStatus.InProgress, Tenant, Parent, Binding);
        WorkItemState replay = WorkItemStateBuilder.InStatus(WorkItemStatus.InProgress, Tenant, Parent, Binding);

        DomainResult result = WorkItemAggregate.Handle(SpawnCommand(suspendParentUntilChildCompletes: true), write);
        foreach (IEventPayload e in result.Events)
        {
            ApplyEvent(write, e);
            ApplyEvent(replay, e);
        }

        replay.Sequence.ShouldBe(write.Sequence);
        replay.Status.ShouldBe(write.Status);
        replay.SpawnedChildWorkItemIds.ShouldBe(write.SpawnedChildWorkItemIds);
        replay.AwaitConditions.ShouldBe(write.AwaitConditions);
    }

    [Fact]
    public void SpawnChild_uses_caller_supplied_child_id_without_generating_another_identity()
    {
        WorkItemId edgeSuppliedChildId = new("edge-child-042");
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.Created, Tenant, Parent);

        ChildSpawned spawned = WorkItemAggregate.Handle(SpawnCommand(childWorkItemId: edgeSuppliedChildId), state)
            .Events
            .Single()
            .ShouldBeOfType<ChildSpawned>();

        spawned.ChildWorkItemId.ShouldBe(edgeSuppliedChildId);
        spawned.ChildWorkItemId.Value.ShouldBe("edge-child-042");
    }

    [Theory]
    [InlineData(WorkItemStatus.Created)]
    [InlineData(WorkItemStatus.Assigned)]
    [InlineData(WorkItemStatus.Queued)]
    [InlineData(WorkItemStatus.InProgress)]
    [InlineData(WorkItemStatus.Suspended)]
    public void SpawnChild_without_suspension_is_accepted_from_every_live_status(WorkItemStatus status)
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(status, Tenant, Parent, Binding);
        long sequenceBefore = state.Sequence;

        DomainResult result = WorkItemAggregate.Handle(SpawnCommand(), state);

        result.IsSuccess.ShouldBeTrue();
        ChildSpawned spawned = result.Events.Single().ShouldBeOfType<ChildSpawned>();
        spawned.Sequence.ShouldBe(sequenceBefore + 1);
        spawned.SuspendParentUntilChildCompletes.ShouldBeFalse();

        state.Apply(spawned);
        // Spawn alone never moves the parent's lifecycle status; it only records the child reference.
        state.Status.ShouldBe(status);
        state.SpawnedChildWorkItemIds.ShouldBe([Child]);
        state.Sequence.ShouldBe(sequenceBefore + 1);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    [InlineData("\u00A0")]
    [InlineData("\u3000")]
    [InlineData("\u00A0\u3000")]
    public void SpawnChild_without_obligation_returns_missing_obligation_rejection_for_the_child(string? obligation)
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.Created, Tenant, Parent);
        long sequenceBefore = state.Sequence;

        DomainResult result = WorkItemAggregate.Handle(SpawnCommand() with { Obligation = obligation }, state);

        result.IsRejection.ShouldBeTrue();
        result.IsSuccess.ShouldBeFalse();
        // Child creation follows CreateWorkItem semantics: a missing obligation is rejected, and the
        // rejection is raised against the child id the caller supplied — never the parent.
        WorkItemCannotBeCreatedWithoutObligation rejection =
            result.Events.Single().ShouldBeOfType<WorkItemCannotBeCreatedWithoutObligation>();
        rejection.TenantId.ShouldBe(Tenant);
        rejection.WorkItemId.ShouldBe(Child);
        state.Apply(rejection);
        state.Status.ShouldBe(WorkItemStatus.Created);
        state.Sequence.ShouldBe(sequenceBefore);
        state.SpawnedChildWorkItemIds.ShouldBeEmpty();
    }

    [Fact]
    public void SpawnChild_with_overlong_whitespace_only_obligation_returns_missing_obligation_rejection_for_the_child()
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.Created, Tenant, Parent);
        long sequenceBefore = state.Sequence;
        string whitespaceOnly = new(' ', WorkItemObligationPolicy.MaxTrimmedLength + 1);

        DomainResult result = WorkItemAggregate.Handle(SpawnCommand() with { Obligation = whitespaceOnly }, state);

        result.IsRejection.ShouldBeTrue();
        WorkItemCannotBeCreatedWithoutObligation rejection = result.Events.ShouldHaveSingleItem()
            .ShouldBeOfType<WorkItemCannotBeCreatedWithoutObligation>();
        rejection.TenantId.ShouldBe(Tenant);
        rejection.WorkItemId.ShouldBe(Child);
        state.Apply(rejection);
        state.Status.ShouldBe(WorkItemStatus.Created);
        state.Sequence.ShouldBe(sequenceBefore);
        state.SpawnedChildWorkItemIds.ShouldBeEmpty();
        state.AwaitConditions.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(ValidBoundedObligations))]
    public void SpawnChild_accepts_bounded_obligations_verbatim_and_advances_ordinal(string obligation)
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.Created, Tenant, Parent);
        long sequenceBefore = state.Sequence;

        DomainResult result = WorkItemAggregate.Handle(SpawnCommand() with { Obligation = obligation }, state);

        result.IsSuccess.ShouldBeTrue();
        ChildSpawned spawned = result.Events.ShouldHaveSingleItem().ShouldBeOfType<ChildSpawned>();
        spawned.Sequence.ShouldBe(sequenceBefore + 1);
        spawned.Obligation.Description.ShouldBe(obligation);

        state.Apply(spawned);
        state.Sequence.ShouldBe(sequenceBefore + 1);
        state.SpawnedChildWorkItemIds.ShouldBe([Child]);
    }

    [Fact]
    public void SpawnChild_with_await_intent_accepts_padded_max_obligation_verbatim_and_advances_ordinal_by_two()
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.InProgress, Tenant, Parent, Binding);
        long sequenceBefore = state.Sequence;
        string paddedMax = "  " + new string('p', WorkItemObligationPolicy.MaxTrimmedLength) + "  ";

        DomainResult result = WorkItemAggregate.Handle(
            SpawnCommand(suspendParentUntilChildCompletes: true) with { Obligation = paddedMax },
            state);

        result.IsSuccess.ShouldBeTrue();
        result.Events.Count.ShouldBe(2);
        ChildSpawned spawned = result.Events[0].ShouldBeOfType<ChildSpawned>();
        WorkItemSuspended suspended = result.Events[1].ShouldBeOfType<WorkItemSuspended>();
        spawned.Obligation.Description.ShouldBe(paddedMax);
        spawned.Sequence.ShouldBe(sequenceBefore + 1);
        suspended.Sequence.ShouldBe(sequenceBefore + 2);
        suspended.AwaitConditions.ShouldBe([new AwaitCondition(Child)]);

        state.Apply(spawned);
        state.Apply(suspended);
        state.Status.ShouldBe(WorkItemStatus.Suspended);
        state.Sequence.ShouldBe(sequenceBefore + 2);
        state.SpawnedChildWorkItemIds.ShouldBe([Child]);
    }

    [Theory]
    [MemberData(nameof(OverLimitObligations))]
    public void SpawnChild_rejects_over_limit_obligation_without_mutation_ordinal_consumption_or_echo(string obligation, string sentinel)
    {
        obligation.AsSpan().Trim().Length.ShouldBe(WorkItemObligationPolicy.MaxTrimmedLength + 1);
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.InProgress, Tenant, Parent, Binding);
        long sequenceBefore = state.Sequence;

        DomainResult rejected = WorkItemAggregate.Handle(
            SpawnCommand(suspendParentUntilChildCompletes: true) with { Obligation = obligation },
            state);

        rejected.IsRejection.ShouldBeTrue();
        rejected.IsSuccess.ShouldBeFalse();
        WorkItemTransitionRejected rejection = rejected.Events.ShouldHaveSingleItem()
            .ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.TenantId.ShouldBe(Tenant);
        rejection.WorkItemId.ShouldBe(Parent);
        rejection.FromStatus.ShouldBe(WorkItemStatus.InProgress);
        rejection.AttemptedAct.ShouldBe(nameof(SpawnChild));
        JsonSerializer.Serialize(rejection).ShouldNotContain(sentinel, Case.Insensitive);

        state.Apply(rejection);
        state.Sequence.ShouldBe(sequenceBefore);
        state.Status.ShouldBe(WorkItemStatus.InProgress);
        state.SpawnedChildWorkItemIds.ShouldBeEmpty();
        state.AwaitConditions.ShouldBeEmpty();

        // Rejections consume zero Works payload ordinals: a subsequent valid spawn gets sequenceBefore + 1.
        DomainResult accepted = WorkItemAggregate.Handle(SpawnCommand(), state);
        accepted.IsSuccess.ShouldBeTrue();
        accepted.Events.ShouldHaveSingleItem().ShouldBeOfType<ChildSpawned>().Sequence.ShouldBe(sequenceBefore + 1);
    }

    [Theory]
    [InlineData(WorkItemStatus.Assigned)]
    [InlineData(WorkItemStatus.Queued)]
    [InlineData(WorkItemStatus.Suspended)]
    public void SpawnChild_rejects_over_limit_obligation_from_other_eligible_statuses(WorkItemStatus status)
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(status, Tenant, Parent, Binding);
        long sequenceBefore = state.Sequence;
        AwaitCondition[] awaitConditions = [.. state.AwaitConditions];
        const string sentinel = "ELIGIBLE-SPAWN-OVERLIMIT-SECRET";
        string oversized = sentinel + new string('x', WorkItemObligationPolicy.MaxTrimmedLength + 1 - sentinel.Length);

        SpawnChild accepted = SpawnCommand();
        DomainResult result = WorkItemAggregate.Handle(accepted with { Obligation = oversized }, state);

        result.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.ShouldBe(new WorkItemTransitionRejected(Tenant, Parent, status, nameof(SpawnChild)));
        JsonSerializer.Serialize(rejection).ShouldNotContain(sentinel, Case.Insensitive);
        state.Apply(rejection);
        state.Status.ShouldBe(status);
        state.Sequence.ShouldBe(sequenceBefore);
        state.SpawnedChildWorkItemIds.ShouldBeEmpty();
        state.AwaitConditions.ShouldBe(awaitConditions);

        WorkItemAggregate.Handle(accepted, state).Events.ShouldHaveSingleItem()
            .ShouldBeOfType<ChildSpawned>().Sequence.ShouldBe(sequenceBefore + 1);
    }

    [Fact]
    public void SpawnChild_over_limit_obligation_at_max_sequence_returns_rejection_without_overflow()
    {
        WorkItemState state = InProgressAt(long.MaxValue);
        const string sentinel = "MAX-SEQ-SPAWN-SECRET";
        string overLimit = sentinel + new string('z', WorkItemObligationPolicy.MaxTrimmedLength + 1 - sentinel.Length);

        DomainResult rejected = WorkItemAggregate.Handle(SpawnCommand() with { Obligation = overLimit }, state);

        rejected.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected rejection = rejected.Events.ShouldHaveSingleItem()
            .ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.TenantId.ShouldBe(Tenant);
        rejection.WorkItemId.ShouldBe(Parent);
        rejection.FromStatus.ShouldBe(WorkItemStatus.InProgress);
        rejection.AttemptedAct.ShouldBe(nameof(SpawnChild));
        JsonSerializer.Serialize(rejection).ShouldNotContain(sentinel, Case.Insensitive);
        state.Sequence.ShouldBe(long.MaxValue);
    }

    [Theory]
    [InlineData(WorkItemStatus.Unknown, false, null)]
    [InlineData(WorkItemStatus.Completed, false, "   ")]
    [InlineData(WorkItemStatus.Created, true, "")]
    [InlineData(WorkItemStatus.Assigned, true, null)]
    [InlineData(WorkItemStatus.Queued, true, "\u00A0")]
    [InlineData(WorkItemStatus.Suspended, true, "\u3000")]
    [InlineData(WorkItemStatus.Cancelled, false, " ")]
    [InlineData(WorkItemStatus.Rejected, false, " ")]
    [InlineData(WorkItemStatus.Expired, false, " ")]
    public void SpawnChild_ineligible_status_precedes_blank_obligation(WorkItemStatus status, bool suspendParent, string? obligation)
    {
        WorkItemState? state = status == WorkItemStatus.Unknown
            ? null
            : WorkItemStateBuilder.InStatus(status, Tenant, Parent, Binding);

        long sequenceBefore = state?.Sequence ?? 0;
        Obligation? obligationBefore = state?.Obligation;

        DomainResult result = WorkItemAggregate.Handle(
            SpawnCommand(suspendParentUntilChildCompletes: suspendParent) with { Obligation = obligation },
            state);

        result.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected rejection = result.Events.ShouldHaveSingleItem()
            .ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.TenantId.ShouldBe(Tenant);
        rejection.WorkItemId.ShouldBe(Parent);
        rejection.FromStatus.ShouldBe(status);
        rejection.AttemptedAct.ShouldBe(nameof(SpawnChild));
        if (state is not null)
        {
            state.Apply(rejection);
            state.Status.ShouldBe(status);
            state.Sequence.ShouldBe(sequenceBefore);
            state.Obligation.ShouldBe(obligationBefore);
            state.SpawnedChildWorkItemIds.ShouldBeEmpty();
        }
    }

    [Theory]
    [InlineData(WorkItemStatus.Unknown, false)]
    [InlineData(WorkItemStatus.Completed, false)]
    [InlineData(WorkItemStatus.Created, true)]
    [InlineData(WorkItemStatus.Assigned, true)]
    [InlineData(WorkItemStatus.Queued, true)]
    [InlineData(WorkItemStatus.Suspended, true)]
    [InlineData(WorkItemStatus.Cancelled, false)]
    [InlineData(WorkItemStatus.Rejected, false)]
    [InlineData(WorkItemStatus.Expired, false)]
    public void SpawnChild_ineligible_status_precedes_over_limit_obligation_without_echo(WorkItemStatus status, bool suspendParent)
    {
        WorkItemState? state = status == WorkItemStatus.Unknown
            ? null
            : WorkItemStateBuilder.InStatus(status, Tenant, Parent, Binding);
        long sequenceBefore = state?.Sequence ?? 0;
        Obligation? obligationBefore = state?.Obligation;
        const string sentinel = "INELIGIBLE-SPAWN-OVERLIMIT-SECRET";
        string overLimit = sentinel + new string('z', WorkItemObligationPolicy.MaxTrimmedLength + 1 - sentinel.Length);

        DomainResult result = WorkItemAggregate.Handle(
            SpawnCommand(suspendParentUntilChildCompletes: suspendParent) with { Obligation = overLimit },
            state);

        result.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected rejection = result.Events.ShouldHaveSingleItem()
            .ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.TenantId.ShouldBe(Tenant);
        rejection.WorkItemId.ShouldBe(Parent);
        rejection.FromStatus.ShouldBe(status);
        rejection.AttemptedAct.ShouldBe(nameof(SpawnChild));
        JsonSerializer.Serialize(rejection).ShouldNotContain(sentinel, Case.Insensitive);
        if (state is not null)
        {
            state.Apply(rejection);
            state.Status.ShouldBe(status);
            state.Sequence.ShouldBe(sequenceBefore);
            state.Obligation.ShouldBe(obligationBefore);
            state.SpawnedChildWorkItemIds.ShouldBeEmpty();
        }
    }

    [Fact]
    public void SpawnChild_blank_and_over_limit_obligation_precede_initial_effort_and_tree_guard()
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.Created, Tenant, Parent);

        DomainResult blankVsEffort = WorkItemAggregate.Handle(
            SpawnCommand(initialEffort: new WorkItemEffort(8m, Hour, 2m)) with { Obligation = "   " },
            state);
        blankVsEffort.IsRejection.ShouldBeTrue();
        blankVsEffort.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemCannotBeCreatedWithoutObligation>()
            .WorkItemId.ShouldBe(Child);

        DomainResult blankVsTree = WorkItemAggregate.Handle(
            SpawnCommand(proposedParentAncestors: [new ParentWorkItemReference(new TenantId("tenant-beta"), new WorkItemId("ancestor-001"))]) with { Obligation = null },
            state);
        blankVsTree.IsRejection.ShouldBeTrue();
        blankVsTree.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemCannotBeCreatedWithoutObligation>()
            .WorkItemId.ShouldBe(Child);

        const string sentinel = "LATER-PRECEDENCE-SPAWN-SECRET";
        string overLimit = sentinel + new string('x', WorkItemObligationPolicy.MaxTrimmedLength + 1 - sentinel.Length);

        DomainResult overLimitVsEffort = WorkItemAggregate.Handle(
            SpawnCommand(initialEffort: new WorkItemEffort(8m, Hour, 2m)) with { Obligation = overLimit },
            state);
        overLimitVsEffort.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected effortRejection = overLimitVsEffort.Events.ShouldHaveSingleItem()
            .ShouldBeOfType<WorkItemTransitionRejected>();
        effortRejection.WorkItemId.ShouldBe(Parent);
        effortRejection.FromStatus.ShouldBe(WorkItemStatus.Created);
        effortRejection.AttemptedAct.ShouldBe(nameof(SpawnChild));
        JsonSerializer.Serialize(effortRejection).ShouldNotContain(sentinel, Case.Insensitive);

        DomainResult overLimitVsTree = WorkItemAggregate.Handle(
            SpawnCommand(proposedParentAncestors: [new ParentWorkItemReference(new TenantId("tenant-beta"), new WorkItemId("ancestor-001"))]) with { Obligation = overLimit },
            state);
        overLimitVsTree.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected treeRejection = overLimitVsTree.Events.ShouldHaveSingleItem()
            .ShouldBeOfType<WorkItemTransitionRejected>();
        treeRejection.WorkItemId.ShouldBe(Parent);
        treeRejection.FromStatus.ShouldBe(WorkItemStatus.Created);
        treeRejection.AttemptedAct.ShouldBe(nameof(SpawnChild));
        JsonSerializer.Serialize(treeRejection).ShouldNotContain(sentinel, Case.Insensitive);
    }

    public static TheoryData<string> ValidBoundedObligations()
        => new()
        {
            "a",
            "  a  ",
            new string('a', WorkItemObligationPolicy.MaxTrimmedLength),
            "  " + new string('b', WorkItemObligationPolicy.MaxTrimmedLength) + "  ",
            "\t\r\n" + new string('c', WorkItemObligationPolicy.MaxTrimmedLength) + "\r\n\t",
            "\u00A0" + new string('d', WorkItemObligationPolicy.MaxTrimmedLength),
            new string('e', WorkItemObligationPolicy.MaxTrimmedLength) + "\u3000",
            "\u00A0" + string.Concat(Enumerable.Repeat("\U0001F600", WorkItemObligationPolicy.MaxTrimmedLength / 2)) + "\u3000",
        };

    public static TheoryData<string, string> OverLimitObligations()
    {
        const string exactSentinel = "EXACT-OVERLIMIT-SPAWN";
        const string paddedSentinel = "PADDED-OVERLIMIT-SPAWN";
        const string crlfSentinel = "CRLF-OVERLIMIT-SPAWN";
        const string surrogateSentinel = "SURROGATE-OVERLIMIT-SPAWN";
        int remainingUnits = WorkItemObligationPolicy.MaxTrimmedLength + 1 - surrogateSentinel.Length;
        string unicodePadded = "\u00A0" + surrogateSentinel
            + string.Concat(Enumerable.Repeat("\U0001F600", remainingUnits / 2))
            + new string('x', remainingUnits % 2) + "\u3000";
        return new TheoryData<string, string>
        {
            { unicodePadded, surrogateSentinel },
            { exactSentinel + new string('a', WorkItemObligationPolicy.MaxTrimmedLength + 1 - exactSentinel.Length), exactSentinel },
            { "  " + paddedSentinel + new string('b', WorkItemObligationPolicy.MaxTrimmedLength + 1 - paddedSentinel.Length) + "  ", paddedSentinel },
            { "\t\r\n" + crlfSentinel + new string('c', WorkItemObligationPolicy.MaxTrimmedLength + 1 - crlfSentinel.Length) + "\r\n\t", crlfSentinel },
            { surrogateSentinel + string.Concat(Enumerable.Repeat("\U0001F600", (WorkItemObligationPolicy.MaxTrimmedLength + 1 - surrogateSentinel.Length) / 2)), surrogateSentinel },
        };
    }

    [Fact]
    public void SpawnChild_tree_guard_rejection_is_replay_safe_and_burns_no_parent_sequence()
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.Created, Tenant, Parent);
        long sequenceBefore = state.Sequence;

        // A spawn that overflows the depth policy is rejected; the parent stream must be left untouched.
        DomainResult rejected = WorkItemAggregate.Handle(SpawnCommand(proposedParentDepth: 32, maxDepth: 32), state);
        rejected.IsRejection.ShouldBeTrue();
        rejected.Events.Single().ShouldBeOfType<WorkItemTreeDepthExceeded>();

        // Handle is pure: the rejected attempt mutated no state and consumed no sequence number.
        state.Sequence.ShouldBe(sequenceBefore);
        state.Status.ShouldBe(WorkItemStatus.Created);
        state.SpawnedChildWorkItemIds.ShouldBeEmpty();

        // Re-handling the same rejected command is deterministic — same rejection, still no success.
        DomainResult replayed = WorkItemAggregate.Handle(SpawnCommand(proposedParentDepth: 32, maxDepth: 32), state);
        replayed.IsRejection.ShouldBeTrue();
        replayed.Events.Single().ShouldBeOfType<WorkItemTreeDepthExceeded>();

        // A subsequent valid spawn still receives the next contiguous sequence, proving neither rejected
        // attempt advanced the parent stream.
        ChildSpawned spawned = WorkItemAggregate.Handle(SpawnCommand(), state)
            .Events
            .Single()
            .ShouldBeOfType<ChildSpawned>();
        spawned.Sequence.ShouldBe(sequenceBefore + 1);
    }

    [Fact]
    public void SpawnChild_duplicate_event_replay_is_idempotent_and_distinct_children_accumulate_in_order()
    {
        WorkItemId firstChild = new("child-001");
        WorkItemId secondChild = new("child-002");
        var state = new WorkItemState();
        state.Apply(new WorkItemCreated(Parent.Value, 1, Tenant, Parent, new Obligation("Parent work")));

        var spawnFirst = new ChildSpawned(Parent.Value, 2, Tenant, Parent, firstChild, new Obligation("First child"));
        var spawnSecond = new ChildSpawned(Parent.Value, 3, Tenant, Parent, secondChild, new Obligation("Second child"));

        state.Apply(spawnFirst);
        state.Apply(spawnFirst); // Duplicate delivery of the same event must not duplicate the reference.
        state.Apply(spawnSecond);

        state.SpawnedChildWorkItemIds.ShouldBe([firstChild, secondChild]);
        state.Sequence.ShouldBe(3);
    }

    [Fact]
    public void SpawnChild_retry_with_existing_child_parent_equal_to_proposed_parent_is_accepted()
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.Created, Tenant, Parent);

        // The caller is reconciling a previously-known child whose recorded parent is already this parent.
        // The tree guard treats a same-parent fact as idempotent, so the retry is accepted — not rejected
        // as a second-parent attachment (contrast with the TreeGuardRejectionCases second-parent case,
        // which supplies a different existing parent).
        DomainResult result = WorkItemAggregate.Handle(
            SpawnCommand(existingChildParent: new ParentWorkItemReference(Tenant, Parent)),
            state);

        result.IsSuccess.ShouldBeTrue();
        ChildSpawned spawned = result.Events.Single().ShouldBeOfType<ChildSpawned>();
        spawned.ChildWorkItemId.ShouldBe(Child);
        spawned.Sequence.ShouldBe(state.Sequence + 1);
    }

    public static IEnumerable<object[]> TreeGuardRejectionCases()
    {
        yield return
        [
            SpawnCommand(
                proposedParentAncestors: [new ParentWorkItemReference(new TenantId("tenant-beta"), new WorkItemId("ancestor-001"))]),
            typeof(WorkItemCannotReferenceParentFromAnotherTenant),
        ];

        yield return
        [
            SpawnCommand(childWorkItemId: Parent),
            typeof(WorkItemTreeCycleRejected),
        ];

        yield return
        [
            SpawnCommand(existingChildParent: new ParentWorkItemReference(Tenant, new WorkItemId("other-parent-001"))),
            typeof(WorkItemCannotReferenceSecondParent),
        ];

        yield return
        [
            SpawnCommand(proposedParentDepth: 32, maxDepth: 32),
            typeof(WorkItemTreeDepthExceeded),
        ];
    }

    private static WorkItemState InProgressAt(long sequence)
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.Assigned, Tenant, Parent, Binding);
        state.Apply(new WorkItemClaimed(Parent.Value, sequence, Tenant, Parent, Binding));
        return state;
    }

    private static SpawnChild SpawnCommand(
        WorkItemId? childWorkItemId = null,
        WorkItemEffort? initialEffort = null,
        WorkItemSchedule? schedule = null,
        ExecutorBinding? executorBinding = null,
        ConversationCorrelationId? conversationCorrelationId = null,
        bool suspendParentUntilChildCompletes = false,
        IReadOnlyList<ParentWorkItemReference>? proposedParentAncestors = null,
        int proposedParentDepth = 1,
        int maxDepth = 32,
        ParentWorkItemReference? existingChildParent = null)
        => new(
            Tenant,
            Parent,
            childWorkItemId ?? Child,
            "Break out child work",
            initialEffort,
            schedule,
            executorBinding,
            conversationCorrelationId,
            suspendParentUntilChildCompletes,
            proposedParentAncestors,
            proposedParentDepth,
            maxDepth,
            existingChildParent);

    private static void ApplyEvent(WorkItemState state, IEventPayload e)
    {
        switch (e)
        {
            case ChildSpawned childSpawned:
                state.Apply(childSpawned);
                break;
            case WorkItemSuspended workItemSuspended:
                state.Apply(workItemSuspended);
                break;
            default:
                throw new InvalidOperationException($"Unexpected event type {e.GetType().Name}.");
        }
    }
}
