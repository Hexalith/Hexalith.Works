using Hexalith.EventStore.Contracts.Events;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Server.Aggregates;

/// <summary>
/// The single, pure executable authority for the work-item lifecycle policy. Given a current
/// <see cref="WorkItemStatus"/> and a <see cref="LifecycleAct"/>, it decides whether the act is
/// accepted (and to which resting target status), rejected (with its stable durable
/// <c>AttemptedAct</c> label), or an idempotent no-op. This table is mechanically cell-compared
/// against <c>docs/lifecycle-transition-matrix.md</c>. It reads no clock, RNG, or I/O.
/// </summary>
internal static class WorkItemLifecycle
{
    /// <summary>
    /// Decides the outcome of applying <paramref name="act"/> to an item currently in
    /// <paramref name="from"/>.
    /// </summary>
    /// <param name="from">The current work-item status (<see cref="WorkItemStatus.Unknown"/> before creation).</param>
    /// <param name="act">The command act being evaluated.</param>
    /// <param name="requeue">
    /// Consulted only for <see cref="LifecycleAct.Reject"/>: from <c>Assigned</c> it selects
    /// <c>Queued</c> when <c>true</c> or terminal <c>Rejected</c> when <c>false</c>; from terminal
    /// <c>Rejected</c> only <c>false</c> is an idempotent no-op.
    /// </param>
    /// <param name="suspendParent">
    /// Consulted only for <see cref="LifecycleAct.SpawnChild"/>: when <c>true</c>, only
    /// <c>InProgress</c> is accepted and transitions to <c>Suspended</c>.
    /// </param>
    /// <param name="completesWork">
    /// Consulted only for <see cref="LifecycleAct.ReportProgress"/>: when <c>true</c>, the target
    /// status is <c>Completed</c>; otherwise <c>InProgress</c>.
    /// </param>
    public static LifecycleOutcome Decide(
        WorkItemStatus from,
        LifecycleAct act,
        bool requeue = true,
        bool suspendParent = false,
        bool completesWork = false)
    {
        string label = RejectionLabel(act);

        return from switch
        {
            WorkItemStatus.Unknown => act switch
            {
                LifecycleAct.CreateWorkItem => LifecycleOutcome.Accept(WorkItemStatus.Created, label),
                _ => LifecycleOutcome.Reject(label),
            },
            WorkItemStatus.Created => act switch
            {
                LifecycleAct.SpawnChild => suspendParent
                    ? LifecycleOutcome.Reject(label)
                    : LifecycleOutcome.Accept(WorkItemStatus.Created, label),
                LifecycleAct.Assign => LifecycleOutcome.Accept(WorkItemStatus.Assigned, label),
                LifecycleAct.Queue => LifecycleOutcome.Accept(WorkItemStatus.Queued, label),
                LifecycleAct.ReEstimate => LifecycleOutcome.Accept(WorkItemStatus.Created, label),
                LifecycleAct.RescheduleWorkItem => LifecycleOutcome.Accept(WorkItemStatus.Created, label),
                LifecycleAct.LinkConversation => LifecycleOutcome.Accept(WorkItemStatus.Created, label),
                LifecycleAct.Cancel => LifecycleOutcome.Accept(WorkItemStatus.Cancelled, label),
                LifecycleAct.Expire => LifecycleOutcome.Accept(WorkItemStatus.Expired, label),
                _ => LifecycleOutcome.Reject(label),
            },
            WorkItemStatus.Assigned => act switch
            {
                LifecycleAct.SpawnChild => suspendParent
                    ? LifecycleOutcome.Reject(label)
                    : LifecycleOutcome.Accept(WorkItemStatus.Assigned, label),
                LifecycleAct.Assign => LifecycleOutcome.Accept(WorkItemStatus.Assigned, label),
                LifecycleAct.Queue => LifecycleOutcome.Accept(WorkItemStatus.Queued, label),
                LifecycleAct.Claim => LifecycleOutcome.Accept(WorkItemStatus.InProgress, label),
                LifecycleAct.ReEstimate => LifecycleOutcome.Accept(WorkItemStatus.Assigned, label),
                LifecycleAct.RescheduleWorkItem => LifecycleOutcome.Accept(WorkItemStatus.Assigned, label),
                LifecycleAct.LinkConversation => LifecycleOutcome.Accept(WorkItemStatus.Assigned, label),
                LifecycleAct.Cancel => LifecycleOutcome.Accept(WorkItemStatus.Cancelled, label),
                LifecycleAct.Reject => LifecycleOutcome.Accept(requeue ? WorkItemStatus.Queued : WorkItemStatus.Rejected, label),
                LifecycleAct.Expire => LifecycleOutcome.Accept(WorkItemStatus.Expired, label),
                _ => LifecycleOutcome.Reject(label),
            },
            WorkItemStatus.Queued => act switch
            {
                LifecycleAct.SpawnChild => suspendParent
                    ? LifecycleOutcome.Reject(label)
                    : LifecycleOutcome.Accept(WorkItemStatus.Queued, label),
                LifecycleAct.Assign => LifecycleOutcome.Accept(WorkItemStatus.Assigned, label),
                LifecycleAct.Claim => LifecycleOutcome.Accept(WorkItemStatus.InProgress, label),
                LifecycleAct.ReEstimate => LifecycleOutcome.Accept(WorkItemStatus.Queued, label),
                LifecycleAct.RescheduleWorkItem => LifecycleOutcome.Accept(WorkItemStatus.Queued, label),
                LifecycleAct.LinkConversation => LifecycleOutcome.Accept(WorkItemStatus.Queued, label),
                LifecycleAct.Cancel => LifecycleOutcome.Accept(WorkItemStatus.Cancelled, label),
                LifecycleAct.Expire => LifecycleOutcome.Accept(WorkItemStatus.Expired, label),
                _ => LifecycleOutcome.Reject(label),
            },
            WorkItemStatus.InProgress => act switch
            {
                LifecycleAct.SpawnChild => LifecycleOutcome.Accept(
                    suspendParent ? WorkItemStatus.Suspended : WorkItemStatus.InProgress,
                    label),
                LifecycleAct.Suspend => LifecycleOutcome.Accept(WorkItemStatus.Suspended, label),
                LifecycleAct.Complete => LifecycleOutcome.Accept(WorkItemStatus.Completed, label),
                LifecycleAct.ReportProgress => LifecycleOutcome.Accept(
                    completesWork ? WorkItemStatus.Completed : WorkItemStatus.InProgress,
                    label),
                LifecycleAct.ReEstimate => LifecycleOutcome.Accept(WorkItemStatus.InProgress, label),
                LifecycleAct.RescheduleWorkItem => LifecycleOutcome.Accept(WorkItemStatus.InProgress, label),
                LifecycleAct.LinkConversation => LifecycleOutcome.Accept(WorkItemStatus.InProgress, label),
                LifecycleAct.Cancel => LifecycleOutcome.Accept(WorkItemStatus.Cancelled, label),
                LifecycleAct.Expire => LifecycleOutcome.Accept(WorkItemStatus.Expired, label),
                _ => LifecycleOutcome.Reject(label),
            },
            WorkItemStatus.Suspended => act switch
            {
                LifecycleAct.SpawnChild => suspendParent
                    ? LifecycleOutcome.Reject(label)
                    : LifecycleOutcome.Accept(WorkItemStatus.Suspended, label),
                LifecycleAct.Resume => LifecycleOutcome.Accept(WorkItemStatus.InProgress, label),
                LifecycleAct.Complete => LifecycleOutcome.Accept(WorkItemStatus.Completed, label),
                LifecycleAct.ReEstimate => LifecycleOutcome.Accept(WorkItemStatus.Suspended, label),
                LifecycleAct.RescheduleWorkItem => LifecycleOutcome.Accept(WorkItemStatus.Suspended, label),
                LifecycleAct.LinkConversation => LifecycleOutcome.Accept(WorkItemStatus.Suspended, label),
                LifecycleAct.Cancel => LifecycleOutcome.Accept(WorkItemStatus.Cancelled, label),
                LifecycleAct.Expire => LifecycleOutcome.Accept(WorkItemStatus.Expired, label),
                _ => LifecycleOutcome.Reject(label),
            },

            // Terminal states: every act is rejected except the exact-duplicate terminal command,
            // which is the idempotent no-op. Already-terminal items are unaffected by cancel/expire.
            WorkItemStatus.Completed => act == LifecycleAct.Complete
                ? LifecycleOutcome.NoOp(label)
                : LifecycleOutcome.Reject(label),
            WorkItemStatus.Cancelled => act == LifecycleAct.Cancel
                ? LifecycleOutcome.NoOp(label)
                : LifecycleOutcome.Reject(label),
            WorkItemStatus.Rejected => act == LifecycleAct.Reject && !requeue
                ? LifecycleOutcome.NoOp(label)
                : LifecycleOutcome.Reject(label),
            WorkItemStatus.Expired => act == LifecycleAct.Expire
                ? LifecycleOutcome.NoOp(label)
                : LifecycleOutcome.Reject(label),

            // Undefined status values fail closed.
            _ => LifecycleOutcome.Reject(label),
        };
    }

    /// <summary>
    /// Decides the outcome of <see cref="ResumeWorkItem"/> including consumed-key idempotency while
    /// <see cref="WorkItemStatus.InProgress"/> and await-condition matching while
    /// <see cref="WorkItemStatus.Suspended"/>.
    /// </summary>
    /// <param name="from">The current work-item status.</param>
    /// <param name="suppliedCondition">The await condition supplied on the resume command.</param>
    /// <param name="currentAwaitConditions">The active ordered await-condition collection on state, if any.</param>
    /// <param name="lastConsumedAwaitCondition">The most recently consumed await condition on state, if any.</param>
    public static LifecycleOutcome DecideResume(
        WorkItemStatus from,
        AwaitCondition? suppliedCondition,
        IReadOnlyList<AwaitCondition>? currentAwaitConditions,
        AwaitCondition? lastConsumedAwaitCondition)
    {
        string label = RejectionLabel(LifecycleAct.Resume);

        if (from == WorkItemStatus.InProgress
            && suppliedCondition is not null
            && suppliedCondition == lastConsumedAwaitCondition)
        {
            return LifecycleOutcome.NoOp(label);
        }

        LifecycleOutcome outcome = Decide(from, LifecycleAct.Resume);
        if (outcome.Decision != LifecycleDecision.Accept)
        {
            return outcome;
        }

        if (suppliedCondition is null
            || currentAwaitConditions is null
            || !currentAwaitConditions.Contains(suppliedCondition))
        {
            return LifecycleOutcome.Reject(label);
        }

        return outcome;
    }

    /// <summary>
    /// Returns the stable durable <c>AttemptedAct</c> rejection label for <paramref name="act"/>.
    /// </summary>
    /// <param name="act">The lifecycle act.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="act"/> is not a defined <see cref="LifecycleAct"/>.</exception>
    public static string RejectionLabel(LifecycleAct act)
        => act switch
        {
            LifecycleAct.Assign => "Assign",
            LifecycleAct.Queue => "Queue",
            LifecycleAct.Claim => "Claim",
            LifecycleAct.Suspend => "Suspend",
            LifecycleAct.Resume => "Resume",
            LifecycleAct.Complete => "Complete",
            LifecycleAct.Cancel => "Cancel",
            LifecycleAct.Reject => "Reject",
            LifecycleAct.Expire => "Expire",
            LifecycleAct.CreateWorkItem => nameof(CreateWorkItem),
            LifecycleAct.SpawnChild => nameof(SpawnChild),
            LifecycleAct.ReportProgress => nameof(ReportProgress),
            LifecycleAct.ReEstimate => nameof(ReEstimate),
            LifecycleAct.RescheduleWorkItem => nameof(RescheduleWorkItem),
            LifecycleAct.LinkConversation => nameof(LinkConversation),
            _ => throw new ArgumentOutOfRangeException(nameof(act), act, "Unsupported lifecycle act."),
        };

    /// <summary>
    /// Verifies that replaying the accepted <paramref name="events"/> batch from
    /// <paramref name="from"/> lands on <paramref name="outcome"/>.<see cref="LifecycleOutcome.Target"/>.
    /// </summary>
    /// <param name="from">The status prior to emitting <paramref name="events"/>.</param>
    /// <param name="outcome">The accepted lifecycle decision.</param>
    /// <param name="events">The success events produced by the handler.</param>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <paramref name="outcome"/> is not <see cref="LifecycleDecision.Accept"/>,
    /// <paramref name="events"/> is empty, an unexpected/rejection payload is included, or the
    /// resulting status does not match <see cref="LifecycleOutcome.Target"/>.
    /// </exception>
    public static void VerifyEmittedTarget(
        WorkItemStatus from,
        LifecycleOutcome outcome,
        IReadOnlyList<IEventPayload> events)
    {
        ArgumentNullException.ThrowIfNull(events);

        if (outcome.Decision != LifecycleDecision.Accept)
        {
            throw new InvalidOperationException(
                $"Cannot verify emitted target for non-accepted lifecycle decision '{outcome.Decision}' ('{outcome.AttemptedAct}').");
        }

        if (outcome.Target == WorkItemStatus.Unknown || !Enum.IsDefined(outcome.Target))
        {
            throw new InvalidOperationException(
                $"Accepted lifecycle transition '{outcome.AttemptedAct}' has invalid target status '{outcome.Target}'.");
        }

        if (string.IsNullOrWhiteSpace(outcome.AttemptedAct))
        {
            throw new InvalidOperationException(
                $"Accepted lifecycle transition targeting '{outcome.Target}' from '{from}' must carry a non-empty AttemptedAct label.");
        }

        if (events.Count == 0)
        {
            throw new InvalidOperationException(
                $"Accepted lifecycle transition '{outcome.AttemptedAct}' from '{from}' emitted no events.");
        }

        WorkItemStatus resultingStatus = from;
        foreach (IEventPayload payload in events)
        {
            resultingStatus = ApplyStatusEffect(resultingStatus, payload);
        }

        if (resultingStatus != outcome.Target)
        {
            throw new InvalidOperationException(
                $"Lifecycle target mismatch for '{outcome.AttemptedAct}': expected '{outcome.Target}' from '{from}', but emitted events reach '{resultingStatus}'.");
        }
    }

    /// <summary>
    /// Resolves a durable <c>AttemptedAct</c> value — either a canonical rejection label or a
    /// historical command-name alias such as <c>AssignWorkItem</c> or <c>ExpireWorkItem</c> — back
    /// to its <see cref="LifecycleAct"/> without rewriting history.
    /// </summary>
    /// <param name="attemptedAct">The durable <c>AttemptedAct</c> string to resolve.</param>
    /// <param name="act">When this method returns <c>true</c>, the resolved <see cref="LifecycleAct"/>.</param>
    public static bool TryResolveAttemptedAct(string? attemptedAct, out LifecycleAct act)
    {
        switch (attemptedAct)
        {
            case "Assign" or nameof(AssignWorkItem):
                act = LifecycleAct.Assign;
                return true;
            case "Queue" or nameof(QueueWorkItem):
                act = LifecycleAct.Queue;
                return true;
            case "Claim" or nameof(ClaimWorkItem):
                act = LifecycleAct.Claim;
                return true;
            case "Suspend" or nameof(SuspendWorkItem):
                act = LifecycleAct.Suspend;
                return true;
            case "Resume" or nameof(ResumeWorkItem):
                act = LifecycleAct.Resume;
                return true;
            case "Complete" or nameof(CompleteWorkItem):
                act = LifecycleAct.Complete;
                return true;
            case "Cancel" or nameof(CancelWorkItem):
                act = LifecycleAct.Cancel;
                return true;
            case "Reject" or nameof(RejectWorkItem):
                act = LifecycleAct.Reject;
                return true;
            case "Expire" or nameof(ExpireWorkItem):
                act = LifecycleAct.Expire;
                return true;
            case nameof(CreateWorkItem):
                act = LifecycleAct.CreateWorkItem;
                return true;
            case nameof(SpawnChild):
                act = LifecycleAct.SpawnChild;
                return true;
            case nameof(ReportProgress):
                act = LifecycleAct.ReportProgress;
                return true;
            case nameof(ReEstimate):
                act = LifecycleAct.ReEstimate;
                return true;
            case nameof(RescheduleWorkItem):
                act = LifecycleAct.RescheduleWorkItem;
                return true;
            case nameof(LinkConversation):
                act = LifecycleAct.LinkConversation;
                return true;
            default:
                act = default;
                return false;
        }
    }

    private static WorkItemStatus ApplyStatusEffect(WorkItemStatus current, IEventPayload payload)
        => payload switch
        {
            WorkItemCreated => WorkItemStatus.Created,
            WorkItemAssigned => WorkItemStatus.Assigned,
            WorkItemQueued => WorkItemStatus.Queued,
            WorkItemClaimed => WorkItemStatus.InProgress,
            WorkItemSuspended => WorkItemStatus.Suspended,
            WorkItemResumed => WorkItemStatus.InProgress,
            ChildSpawned => current,
            ProgressReported => current,
            ReEstimated => current,
            WorkItemRescheduled => current,
            ConversationLinked => current,
            WorkItemCompleted => WorkItemStatus.Completed,
            WorkItemCancelled => WorkItemStatus.Cancelled,
            WorkItemRejected rejected => rejected.Requeue ? WorkItemStatus.Queued : WorkItemStatus.Rejected,
            WorkItemExpired => WorkItemStatus.Expired,
            _ => throw new InvalidOperationException(
                $"Unexpected event payload '{payload?.GetType().Name ?? "null"}' in accepted lifecycle transition."),
        };
}
