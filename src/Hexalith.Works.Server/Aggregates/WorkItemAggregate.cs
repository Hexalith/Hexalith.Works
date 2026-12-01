using Hexalith.EventStore.Contracts.Results;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.Events.Rejections;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Server.Aggregates;

public static class WorkItemAggregate
{
    public static DomainResult Handle(CreateWorkItem command, WorkItemState? state)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.TenantId);
        ArgumentNullException.ThrowIfNull(command.WorkItemId);

        // Pre-creation (null state or the Unknown sentinel) is the only entry point for Create: a
        // create handled against any established status — non-terminal or terminal — is rejected, so a
        // duplicate or late create can never re-emit WorkItemCreated and reset an existing lifecycle.
        WorkItemStatus from = CurrentStatus(state);
        if (from != WorkItemStatus.Unknown)
        {
            return Reject(command.TenantId, command.WorkItemId, from, nameof(CreateWorkItem));
        }

        if (command.Expiry is not null && !command.Expiry.IsValidFor(command.TenantId, command.WorkItemId))
        {
            return Reject(command.TenantId, command.WorkItemId, from, nameof(CreateWorkItem));
        }

        if (string.IsNullOrWhiteSpace(command.Obligation))
        {
            return DomainResult.Rejection([
                new WorkItemCannotBeCreatedWithoutObligation(command.TenantId, command.WorkItemId),
            ]);
        }

        if (command.InitialEffort is not null && command.InitialEffort.Done != 0)
        {
            return RejectInitialEffort(command.TenantId, command.WorkItemId, command.InitialEffort.Done);
        }

        // Events are trusted on replay; command handling is the write-side tree-shape boundary. The
        // ancestor/depth facts are caller-fed (mirroring SpawnChild) so the depth-cap and ancestor-cycle
        // checks hold for parented creates without the aggregate reading EventStore or projections.
        WorkTreeAttachmentValidationResult treeValidation = WorkTreeAttachmentGuard.Validate(
            new WorkTreeAttachmentFacts(
                command.TenantId,
                command.WorkItemId,
                command.Parent,
                state?.Parent,
                command.ProposedParentAncestors ?? [],
                command.ProposedParentDepth,
                command.MaxDepth));
        if (!treeValidation.IsAccepted)
        {
            return DomainResult.Rejection([treeValidation.Rejection!]);
        }

        var created = new WorkItemCreated(
            command.WorkItemId.Value,
            NextSequence(state),
            command.TenantId,
            command.WorkItemId,
            new Obligation(command.Obligation),
            command.InitialEffort,
            command.Schedule,
            command.Parent,
            command.ExecutorBinding,
            command.ConversationCorrelationId,
            command.Expiry);

        return DomainResult.Success([created]);
    }

    public static DomainResult Handle(SpawnChild command, WorkItemState? state)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.TenantId);
        ArgumentNullException.ThrowIfNull(command.WorkItemId);
        ArgumentNullException.ThrowIfNull(command.ChildWorkItemId);

        WorkItemStatus from = CurrentStatus(state);
        if (!IsLive(from))
        {
            return Reject(command.TenantId, command.WorkItemId, from, nameof(SpawnChild));
        }

        if (command.SuspendParentUntilChildCompletes && from != WorkItemStatus.InProgress)
        {
            return Reject(command.TenantId, command.WorkItemId, from, nameof(SpawnChild));
        }

        if (string.IsNullOrWhiteSpace(command.Obligation))
        {
            return DomainResult.Rejection([
                new WorkItemCannotBeCreatedWithoutObligation(command.TenantId, command.ChildWorkItemId),
            ]);
        }

        if (command.InitialEffort is not null && command.InitialEffort.Done != 0)
        {
            // Child creation follows CreateWorkItem semantics: the rejection is raised against the
            // child id the caller supplied — never the parent.
            return RejectInitialEffort(command.TenantId, command.ChildWorkItemId, command.InitialEffort.Done);
        }

        IReadOnlyList<ParentWorkItemReference> ancestors = command.ProposedParentAncestors ?? [];
        if (state?.Parent is { } recordedParent && !ancestors.Contains(recordedParent))
        {
            ancestors = [recordedParent, .. ancestors];
        }

        ParentWorkItemReference proposedParent = new(command.TenantId, command.WorkItemId);
        WorkTreeAttachmentValidationResult treeValidation = WorkTreeAttachmentGuard.Validate(
            new WorkTreeAttachmentFacts(
                command.TenantId,
                command.ChildWorkItemId,
                proposedParent,
                command.ExistingChildParent,
                ancestors,
                command.ProposedParentDepth,
                command.MaxDepth));
        if (!treeValidation.IsAccepted)
        {
            return DomainResult.Rejection([treeValidation.Rejection!]);
        }

        int eventCount = command.SuspendParentUntilChildCompletes ? 2 : 1;
        long sequence = NextSequence(state, eventCount);
        var spawned = new ChildSpawned(
            command.WorkItemId.Value,
            sequence,
            command.TenantId,
            command.WorkItemId,
            command.ChildWorkItemId,
            new Obligation(command.Obligation),
            command.InitialEffort,
            command.Schedule,
            command.ExecutorBinding,
            command.ConversationCorrelationId,
            command.SuspendParentUntilChildCompletes);

        if (!command.SuspendParentUntilChildCompletes)
        {
            return DomainResult.Success([spawned]);
        }

        return DomainResult.Success([
            spawned,
            new WorkItemSuspended(
                command.WorkItemId.Value,
                checked(sequence + 1),
                command.TenantId,
                command.WorkItemId,
                [new AwaitCondition(command.ChildWorkItemId)]),
        ]);
    }

    public static DomainResult Handle(AssignWorkItem command, WorkItemState? state)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.TenantId);
        ArgumentNullException.ThrowIfNull(command.WorkItemId);
        ArgumentNullException.ThrowIfNull(command.Binding);

        WorkItemStatus from = CurrentStatus(state);
        LifecycleOutcome outcome = WorkItemLifecycle.Decide(from, LifecycleAct.Assign);
        return outcome.Decision switch
        {
            LifecycleDecision.Accept => DomainResult.Success([
                new WorkItemAssigned(command.WorkItemId.Value, NextSequence(state), command.TenantId, command.WorkItemId, command.Binding)]),
            LifecycleDecision.NoOp => DomainResult.NoOp(),
            _ => Reject(command.TenantId, command.WorkItemId, from, nameof(LifecycleAct.Assign)),
        };
    }

    public static DomainResult Handle(QueueWorkItem command, WorkItemState? state)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.TenantId);
        ArgumentNullException.ThrowIfNull(command.WorkItemId);

        WorkItemStatus from = CurrentStatus(state);
        LifecycleOutcome outcome = WorkItemLifecycle.Decide(from, LifecycleAct.Queue);
        return outcome.Decision switch
        {
            LifecycleDecision.Accept => DomainResult.Success([
                new WorkItemQueued(command.WorkItemId.Value, NextSequence(state), command.TenantId, command.WorkItemId)]),
            LifecycleDecision.NoOp => DomainResult.NoOp(),
            _ => Reject(command.TenantId, command.WorkItemId, from, nameof(LifecycleAct.Queue)),
        };
    }

    public static DomainResult Handle(ClaimWorkItem command, WorkItemState? state)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.TenantId);
        ArgumentNullException.ThrowIfNull(command.WorkItemId);
        ArgumentNullException.ThrowIfNull(command.Binding);

        WorkItemStatus from = CurrentStatus(state);
        LifecycleOutcome outcome = WorkItemLifecycle.Decide(from, LifecycleAct.Claim);
        return outcome.Decision switch
        {
            LifecycleDecision.Accept => DomainResult.Success([
                new WorkItemClaimed(command.WorkItemId.Value, NextSequence(state), command.TenantId, command.WorkItemId, command.Binding)]),
            LifecycleDecision.NoOp => DomainResult.NoOp(),
            _ => Reject(command.TenantId, command.WorkItemId, from, nameof(LifecycleAct.Claim)),
        };
    }

    public static DomainResult Handle(SuspendWorkItem command, WorkItemState? state)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.TenantId);
        ArgumentNullException.ThrowIfNull(command.WorkItemId);

        WorkItemStatus from = CurrentStatus(state);
        if (command.AwaitConditions is not { Count: > 0 } || command.AwaitConditions.Any(static condition => condition is null))
        {
            return Reject(command.TenantId, command.WorkItemId, from, nameof(LifecycleAct.Suspend));
        }

        LifecycleOutcome outcome = WorkItemLifecycle.Decide(from, LifecycleAct.Suspend);
        return outcome.Decision switch
        {
            LifecycleDecision.Accept => DomainResult.Success([
                new WorkItemSuspended(command.WorkItemId.Value, NextSequence(state), command.TenantId, command.WorkItemId, command.AwaitConditions)]),
            LifecycleDecision.NoOp => DomainResult.NoOp(),
            _ => Reject(command.TenantId, command.WorkItemId, from, nameof(LifecycleAct.Suspend)),
        };
    }

    public static DomainResult Handle(ResumeWorkItem command, WorkItemState? state)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.TenantId);
        ArgumentNullException.ThrowIfNull(command.WorkItemId);

        WorkItemStatus from = CurrentStatus(state);
        if (from == WorkItemStatus.InProgress
            && command.AwaitCondition is not null
            && command.AwaitCondition == state?.LastConsumedAwaitCondition)
        {
            return DomainResult.NoOp();
        }

        if (from == WorkItemStatus.Suspended
            && (command.AwaitCondition is null || state?.AwaitConditions.Contains(command.AwaitCondition) != true))
        {
            return Reject(command.TenantId, command.WorkItemId, from, nameof(LifecycleAct.Resume));
        }

        LifecycleOutcome outcome = WorkItemLifecycle.Decide(from, LifecycleAct.Resume);
        return outcome.Decision switch
        {
            LifecycleDecision.Accept => DomainResult.Success([
                new WorkItemResumed(command.WorkItemId.Value, NextSequence(state), command.TenantId, command.WorkItemId, command.AwaitCondition)]),
            LifecycleDecision.NoOp => DomainResult.NoOp(),
            _ => Reject(command.TenantId, command.WorkItemId, from, nameof(LifecycleAct.Resume)),
        };
    }

    public static DomainResult Handle(CompleteWorkItem command, WorkItemState? state)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.TenantId);
        ArgumentNullException.ThrowIfNull(command.WorkItemId);

        WorkItemStatus from = CurrentStatus(state);
        LifecycleOutcome outcome = WorkItemLifecycle.Decide(from, LifecycleAct.Complete);
        return outcome.Decision switch
        {
            LifecycleDecision.Accept => DomainResult.Success([
                new WorkItemCompleted(command.WorkItemId.Value, NextSequence(state), command.TenantId, command.WorkItemId)]),
            LifecycleDecision.NoOp => DomainResult.NoOp(),
            _ => Reject(command.TenantId, command.WorkItemId, from, nameof(LifecycleAct.Complete)),
        };
    }

    public static DomainResult Handle(ReportProgress command, WorkItemState? state)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.TenantId);
        ArgumentNullException.ThrowIfNull(command.WorkItemId);
        ArgumentNullException.ThrowIfNull(command.Unit);

        WorkItemStatus from = CurrentStatus(state);
        if (from != WorkItemStatus.InProgress)
        {
            return Reject(command.TenantId, command.WorkItemId, from, nameof(ReportProgress));
        }

        if (command.DoneDelta <= 0)
        {
            return RejectProgress(command.TenantId, command.WorkItemId, "Done delta must be positive.");
        }

        WorkItemEffort? effort = state?.InitialEffort;
        if (effort is null)
        {
            return RejectProgress(command.TenantId, command.WorkItemId, "Progress requires estimated effort.");
        }

        if (command.Unit != effort.Unit)
        {
            return RejectProgress(command.TenantId, command.WorkItemId, "Progress unit must match the established effort unit.");
        }

        WorkItemEffort updatedEffort = effort.Report(command.DoneDelta);
        bool completes = updatedEffort.Remaining == 0;
        int eventCount = completes ? 2 : 1;
        long progressSequence = NextSequence(state, eventCount);
        var progressReported = new ProgressReported(
            command.WorkItemId.Value,
            progressSequence,
            command.TenantId,
            command.WorkItemId,
            command.DoneDelta,
            command.Unit,
            command.Note);

        if (completes)
        {
            return DomainResult.Success([
                progressReported,
                new WorkItemCompleted(command.WorkItemId.Value, checked(progressSequence + 1), command.TenantId, command.WorkItemId),
            ]);
        }

        return DomainResult.Success([progressReported]);
    }

    public static DomainResult Handle(ReEstimate command, WorkItemState? state)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.TenantId);
        ArgumentNullException.ThrowIfNull(command.WorkItemId);
        ArgumentNullException.ThrowIfNull(command.Unit);

        WorkItemStatus from = CurrentStatus(state);
        if (!IsLive(from))
        {
            return Reject(command.TenantId, command.WorkItemId, from, nameof(ReEstimate));
        }

        if (command.Estimated < 0)
        {
            return RejectReEstimate(command.TenantId, command.WorkItemId, "Estimated effort must be non-negative.");
        }

        WorkItemEffort? effort = state?.InitialEffort;
        if (effort is not null && command.Unit != effort.Unit)
        {
            return RejectReEstimate(command.TenantId, command.WorkItemId, "Re-estimate unit must match the established effort unit.");
        }

        return DomainResult.Success([
            new ReEstimated(
                command.WorkItemId.Value,
                NextSequence(state),
                command.TenantId,
                command.WorkItemId,
                command.Estimated,
                command.Unit,
                command.Note),
        ]);
    }

    public static DomainResult Handle(RescheduleWorkItem command, WorkItemState? state)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.TenantId);
        ArgumentNullException.ThrowIfNull(command.WorkItemId);
        ArgumentNullException.ThrowIfNull(command.Schedule);

        WorkItemStatus from = CurrentStatus(state);
        if (!IsLive(from))
        {
            return Reject(command.TenantId, command.WorkItemId, from, nameof(RescheduleWorkItem));
        }

        if (!WorkItemExpirySchedule.IsValidReplacement(state?.Expiry, command.Expiry, command.TenantId, command.WorkItemId))
        {
            return Reject(command.TenantId, command.WorkItemId, from, nameof(RescheduleWorkItem));
        }

        return DomainResult.Success([
            new WorkItemRescheduled(
                command.WorkItemId.Value,
                NextSequence(state),
                command.TenantId,
                command.WorkItemId,
                command.Schedule,
                command.Note,
                command.Expiry),
        ]);
    }

    public static DomainResult Handle(LinkConversation command, WorkItemState? state)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.TenantId);
        ArgumentNullException.ThrowIfNull(command.WorkItemId);
        ArgumentNullException.ThrowIfNull(command.ConversationCorrelationId);

        EnsureEstablishedIdentityMatches(command.TenantId, command.WorkItemId, state);

        ConversationCorrelationId? existing = state?.ConversationCorrelationId;
        if (existing == command.ConversationCorrelationId)
        {
            return DomainResult.NoOp();
        }

        if (existing is not null)
        {
            return DomainResult.Rejection([
                new WorkItemConversationLinkRejected(
                    command.TenantId,
                    command.WorkItemId,
                    existing,
                    command.ConversationCorrelationId),
            ]);
        }

        WorkItemStatus from = CurrentStatus(state);
        if (!IsLive(from))
        {
            return Reject(command.TenantId, command.WorkItemId, from, nameof(LinkConversation));
        }

        return DomainResult.Success([
            new ConversationLinked(
                command.WorkItemId.Value,
                NextSequence(state),
                command.TenantId,
                command.WorkItemId,
                command.ConversationCorrelationId),
        ]);
    }

    public static DomainResult Handle(CancelWorkItem command, WorkItemState? state)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.TenantId);
        ArgumentNullException.ThrowIfNull(command.WorkItemId);

        WorkItemStatus from = CurrentStatus(state);
        LifecycleOutcome outcome = WorkItemLifecycle.Decide(from, LifecycleAct.Cancel);
        return outcome.Decision switch
        {
            LifecycleDecision.Accept => DomainResult.Success([
                new WorkItemCancelled(command.WorkItemId.Value, NextSequence(state), command.TenantId, command.WorkItemId)]),
            LifecycleDecision.NoOp => DomainResult.NoOp(),
            _ => Reject(command.TenantId, command.WorkItemId, from, nameof(LifecycleAct.Cancel)),
        };
    }

    public static DomainResult Handle(RejectWorkItem command, WorkItemState? state)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.TenantId);
        ArgumentNullException.ThrowIfNull(command.WorkItemId);

        WorkItemStatus from = CurrentStatus(state);
        LifecycleOutcome outcome = WorkItemLifecycle.Decide(from, LifecycleAct.Reject, command.Requeue);
        return outcome.Decision switch
        {
            LifecycleDecision.Accept => DomainResult.Success([
                new WorkItemRejected(command.WorkItemId.Value, NextSequence(state), command.TenantId, command.WorkItemId, command.Requeue)]),
            LifecycleDecision.NoOp => DomainResult.NoOp(),
            _ => Reject(command.TenantId, command.WorkItemId, from, nameof(LifecycleAct.Reject)),
        };
    }

    public static DomainResult Handle(ExpireWorkItem command, WorkItemState? state)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.TenantId);
        ArgumentNullException.ThrowIfNull(command.WorkItemId);

        WorkItemStatus from = CurrentStatus(state);
        if (command.ExpiryWitness is not null && (state?.Expiry != command.ExpiryWitness
                || !command.ExpiryWitness.IsValidFor(command.TenantId, command.WorkItemId))
            || state?.Expiry is not null && command.ExpiryWitness is null)
        {
            return Reject(command.TenantId, command.WorkItemId, from, nameof(ExpireWorkItem));
        }

        LifecycleOutcome outcome = WorkItemLifecycle.Decide(from, LifecycleAct.Expire);
        return outcome.Decision switch
        {
            LifecycleDecision.Accept => DomainResult.Success([
                new WorkItemExpired(command.WorkItemId.Value, NextSequence(state), command.TenantId, command.WorkItemId, command.ExpiryWitness)]),
            LifecycleDecision.NoOp => DomainResult.NoOp(),
            _ => Reject(command.TenantId, command.WorkItemId, from, nameof(LifecycleAct.Expire)),
        };
    }

    /// <summary>Handles a separately authenticated cascade purpose; adapters must establish delegated origin first.</summary>
    public static DomainResult HandleDelegatedCascadeExpiry(ExpireWorkItem command, WorkItemState? state)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.TenantId);
        ArgumentNullException.ThrowIfNull(command.WorkItemId);
        EnsureEstablishedIdentityMatches(command.TenantId, command.WorkItemId, state);
        WorkItemStatus from = CurrentStatus(state);
        if (command.ExpiryWitness is not null)
            return Reject(command.TenantId, command.WorkItemId, from, nameof(ExpireWorkItem));
        LifecycleOutcome outcome = WorkItemLifecycle.Decide(from, LifecycleAct.Expire);
        return outcome.Decision switch
        {
            LifecycleDecision.Accept => DomainResult.Success([
                new WorkItemExpired(command.WorkItemId.Value, NextSequence(state), command.TenantId, command.WorkItemId)]),
            LifecycleDecision.NoOp => DomainResult.NoOp(),
            _ => Reject(command.TenantId, command.WorkItemId, from, nameof(ExpireWorkItem)),
        };
    }

    // "Not created" (null state or the Unknown pre-creation sentinel) rejects every lifecycle command.
    private static WorkItemStatus CurrentStatus(WorkItemState? state)
        => state?.Status ?? WorkItemStatus.Unknown;

    // Monotonic state-changing payload ordinal assignment. Rejections leave WorkItemState.Sequence
    // unchanged even though EventStore persists them at their own envelope SequenceNumber, so a
    // rejection-only state still assigns WorkItemCreated payload Sequence 1.
    private static long NextSequence(WorkItemState? state, int eventCount = 1)
    {
        long current = state?.Sequence ?? 0;
        if (current > long.MaxValue - eventCount)
        {
            throw new OverflowException("Work item event ordinals are exhausted.");
        }

        return checked(current + 1);
    }

    private static bool IsLive(WorkItemStatus status)
        => status is WorkItemStatus.Created
            or WorkItemStatus.Assigned
            or WorkItemStatus.Queued
            or WorkItemStatus.InProgress
            or WorkItemStatus.Suspended;

    private static void EnsureEstablishedIdentityMatches(TenantId tenantId, WorkItemId workItemId, WorkItemState? state)
    {
        if (state is null || state.Status == WorkItemStatus.Unknown)
        {
            return;
        }

        if (state.TenantId != tenantId || state.WorkItemId != workItemId)
        {
            throw new InvalidOperationException("LinkConversation payload identity does not match the established work-item state.");
        }
    }

    private static DomainResult Reject(TenantId tenantId, WorkItemId workItemId, WorkItemStatus from, string attemptedAct)
        => DomainResult.Rejection([new WorkItemTransitionRejected(tenantId, workItemId, from, attemptedAct)]);

    private static DomainResult RejectProgress(TenantId tenantId, WorkItemId workItemId, string reason)
        => DomainResult.Rejection([new WorkItemProgressRejected(tenantId, workItemId, reason)]);

    private static DomainResult RejectReEstimate(TenantId tenantId, WorkItemId workItemId, string reason)
        => DomainResult.Rejection([new WorkItemReEstimateRejected(tenantId, workItemId, reason)]);

    private static DomainResult RejectInitialEffort(TenantId tenantId, WorkItemId workItemId, decimal done)
        => DomainResult.Rejection([new WorkItemInitialEffortRejected(tenantId, workItemId, done)]);
}
