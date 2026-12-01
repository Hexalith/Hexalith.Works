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

public sealed class WorkItemOrdinalOverflowTests
{
    private static readonly TenantId Tenant = new("tenant-alpha");
    private static readonly WorkItemId Item = new("work-001");
    private static readonly Unit Hour = new("hour");
    private static readonly ExecutorBinding Binding = WorkItemStateBuilder.DefaultBinding();
    private static readonly AwaitCondition ResumeSignal = WorkItemStateBuilder.DefaultAwaitCondition();
    private static readonly ConversationCorrelationId Conversation = new("conversation-001");

    [Theory]
    [InlineData(nameof(CreateWorkItem), WorkItemStatus.Unknown, typeof(WorkItemCreated))]
    [InlineData(nameof(AssignWorkItem), WorkItemStatus.Created, typeof(WorkItemAssigned))]
    [InlineData(nameof(QueueWorkItem), WorkItemStatus.Created, typeof(WorkItemQueued))]
    [InlineData(nameof(ClaimWorkItem), WorkItemStatus.Assigned, typeof(WorkItemClaimed))]
    [InlineData(nameof(SuspendWorkItem), WorkItemStatus.InProgress, typeof(WorkItemSuspended))]
    [InlineData(nameof(ResumeWorkItem), WorkItemStatus.Suspended, typeof(WorkItemResumed))]
    [InlineData(nameof(CompleteWorkItem), WorkItemStatus.InProgress, typeof(WorkItemCompleted))]
    [InlineData(nameof(ReEstimate), WorkItemStatus.Created, typeof(ReEstimated))]
    [InlineData(nameof(RescheduleWorkItem), WorkItemStatus.Created, typeof(WorkItemRescheduled))]
    [InlineData(nameof(LinkConversation), WorkItemStatus.Created, typeof(ConversationLinked))]
    [InlineData(nameof(CancelWorkItem), WorkItemStatus.Created, typeof(WorkItemCancelled))]
    [InlineData(nameof(RejectWorkItem), WorkItemStatus.Assigned, typeof(WorkItemRejected))]
    [InlineData(nameof(ExpireWorkItem), WorkItemStatus.Created, typeof(WorkItemExpired))]
    [InlineData(nameof(WorkItemAggregate.HandleDelegatedCascadeExpiry), WorkItemStatus.Created, typeof(WorkItemExpired))]
    public void SingleEventHandlersUseLastOrdinalAndThrowWhenExhausted(string handler, WorkItemStatus status, Type eventType)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        WorkItemState oneOrdinalLeft = AtSequence(status, long.MaxValue - 1);

        DomainResult result = Handle(handler, oneOrdinalLeft);

        result.IsSuccess.ShouldBeTrue();
        IEventPayload payload = result.Events.ShouldHaveSingleItem();
        payload.GetType().ShouldBe(eventType);
        eventType.GetProperty(nameof(WorkItemCreated.Sequence)).ShouldNotBeNull()
            .GetValue(payload).ShouldBeOfType<long>().ShouldBe(long.MaxValue);

        WorkItemState exhausted = AtSequence(status, long.MaxValue);

        OverflowException error = Should.Throw<OverflowException>(() => Handle(handler, exhausted));

        error.Message.ShouldBe("Work item event ordinals are exhausted.");
        exhausted.Sequence.ShouldBe(long.MaxValue);
        exhausted.Status.ShouldBe(status);
    }

    [Fact]
    public void RejectionsConsumeNoOrdinalAtTheLimit()
    {
        WorkItemState state = AtSequence(WorkItemStatus.InProgress, long.MaxValue);

        DomainResult illegalTransition = WorkItemAggregate.Handle(new CreateWorkItem(Tenant, Item, "Duplicate create"), state);
        DomainResult invalidProgress = WorkItemAggregate.Handle(new ReportProgress(Tenant, Item, 0m, Hour), state);
        var noObligation = new SpawnChild(Tenant, Item, new WorkItemId("child-001"), Obligation: null);
        DomainResult invalidSpawn = WorkItemAggregate.Handle(noObligation, state);

        illegalTransition.IsRejection.ShouldBeTrue();
        _ = illegalTransition.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemTransitionRejected>();
        invalidProgress.IsRejection.ShouldBeTrue();
        _ = invalidProgress.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemProgressRejected>();
        invalidSpawn.IsRejection.ShouldBeTrue();
        _ = invalidSpawn.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemCannotBeCreatedWithoutObligation>();
        state.Sequence.ShouldBe(long.MaxValue);
        state.Status.ShouldBe(WorkItemStatus.InProgress);
    }

    [Theory]
    [InlineData(nameof(CompleteWorkItem), WorkItemStatus.Completed)]
    [InlineData(nameof(CancelWorkItem), WorkItemStatus.Cancelled)]
    [InlineData(nameof(RejectWorkItem), WorkItemStatus.Rejected)]
    [InlineData(nameof(ExpireWorkItem), WorkItemStatus.Expired)]
    [InlineData(nameof(WorkItemAggregate.HandleDelegatedCascadeExpiry), WorkItemStatus.Expired)]
    public void DuplicateTerminalCommandsConsumeNoOrdinalsAtTheLimit(string handler, WorkItemStatus status)
    {
        WorkItemState state = AtSequence(status, long.MaxValue);

        AssertNoOpAtLimit(Handle(handler, state), state, status);
    }

    [Fact]
    public void DuplicateResumeConsumesNoOrdinalAtTheLimit()
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.Suspended, Tenant, Item, Binding);
        state.Apply(new WorkItemResumed(Item.Value, long.MaxValue, Tenant, Item, ResumeSignal));

        AssertNoOpAtLimit(Handle(nameof(ResumeWorkItem), state), state, WorkItemStatus.InProgress);
    }

    [Fact]
    public void DuplicateConversationLinkConsumesNoOrdinalAtTheLimit()
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.Created, Tenant, Item, Binding);
        state.Apply(new ConversationLinked(Item.Value, long.MaxValue, Tenant, Item, Conversation));

        AssertNoOpAtLimit(Handle(nameof(LinkConversation), state), state, WorkItemStatus.Created);
    }

    private static WorkItemState AtSequence(WorkItemStatus status, long sequence)
    {
        WorkItemState state = WorkItemStateBuilder.InStatus(status, Tenant, Item, Binding);
        // This fold sets the synthetic boundary ordinal while preserving status, including Unknown for the create handler.
        state.Apply(new ReEstimated(Item.Value, sequence, Tenant, Item, 8m, Hour));
        return state;
    }

    private static DomainResult Handle(string handler, WorkItemState state)
        => handler switch
        {
            nameof(CreateWorkItem) => WorkItemAggregate.Handle(new CreateWorkItem(Tenant, Item, "Ordinal boundary"), state),
            nameof(AssignWorkItem) => WorkItemAggregate.Handle(new AssignWorkItem(Tenant, Item, Binding), state),
            nameof(QueueWorkItem) => WorkItemAggregate.Handle(new QueueWorkItem(Tenant, Item), state),
            nameof(ClaimWorkItem) => WorkItemAggregate.Handle(new ClaimWorkItem(Tenant, Item, Binding), state),
            nameof(SuspendWorkItem) => WorkItemAggregate.Handle(new SuspendWorkItem(Tenant, Item, [ResumeSignal]), state),
            nameof(ResumeWorkItem) => WorkItemAggregate.Handle(new ResumeWorkItem(Tenant, Item, ResumeSignal), state),
            nameof(CompleteWorkItem) => WorkItemAggregate.Handle(new CompleteWorkItem(Tenant, Item), state),
            nameof(ReEstimate) => WorkItemAggregate.Handle(new ReEstimate(Tenant, Item, 9m, Hour), state),
            nameof(RescheduleWorkItem) => WorkItemAggregate.Handle(new RescheduleWorkItem(Tenant, Item, new WorkItemSchedule(Priority.High, null)), state),
            nameof(LinkConversation) => WorkItemAggregate.Handle(new LinkConversation(Tenant, Item, Conversation), state),
            nameof(CancelWorkItem) => WorkItemAggregate.Handle(new CancelWorkItem(Tenant, Item), state),
            nameof(RejectWorkItem) => WorkItemAggregate.Handle(new RejectWorkItem(Tenant, Item, Requeue: false), state),
            nameof(ExpireWorkItem) => WorkItemAggregate.Handle(new ExpireWorkItem(Tenant, Item), state),
            nameof(WorkItemAggregate.HandleDelegatedCascadeExpiry) => WorkItemAggregate.HandleDelegatedCascadeExpiry(new ExpireWorkItem(Tenant, Item), state),
            _ => throw new ArgumentOutOfRangeException(nameof(handler), handler, "Unknown single-event handler."),
        };

    private static void AssertNoOpAtLimit(DomainResult result, WorkItemState state, WorkItemStatus status)
    {
        result.IsNoOp.ShouldBeTrue();
        result.Events.ShouldBeEmpty();
        state.Sequence.ShouldBe(long.MaxValue);
        state.Status.ShouldBe(status);
    }
}
