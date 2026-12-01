using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Server.Aggregates;

/// <summary>
/// The decision returned by <see cref="WorkItemLifecycle"/>: an outcome kind, the expected resting
/// <see cref="WorkItemStatus"/> for <see cref="LifecycleDecision.Accept"/>, and the stable durable
/// <see cref="AttemptedAct"/> rejection label for the evaluated act.
/// </summary>
/// <param name="Decision">The lifecycle decision kind.</param>
/// <param name="Target">The expected post-replay status when <paramref name="Decision"/> is <see cref="LifecycleDecision.Accept"/>.</param>
/// <param name="AttemptedAct">The stable durable rejection label associated with the evaluated act.</param>
internal readonly record struct LifecycleOutcome(
    LifecycleDecision Decision,
    WorkItemStatus Target,
    string AttemptedAct)
{
    /// <summary>Creates an accepted transition to <paramref name="target"/>.</summary>
    /// <param name="target">The expected resting status after replaying emitted events.</param>
    /// <param name="attemptedAct">The stable durable rejection label for the evaluated act.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="target"/> is <see cref="WorkItemStatus.Unknown"/> or undefined.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="attemptedAct"/> is null, empty, or whitespace.</exception>
    public static LifecycleOutcome Accept(WorkItemStatus target, string attemptedAct)
    {
        if (target == WorkItemStatus.Unknown || !Enum.IsDefined(target))
        {
            throw new ArgumentOutOfRangeException(
                nameof(target),
                target,
                "Accepted lifecycle transitions must target a defined non-Unknown status.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(attemptedAct);
        return new(LifecycleDecision.Accept, target, attemptedAct);
    }

    /// <summary>Creates a rejected (illegal) transition carrying <paramref name="attemptedAct"/>.</summary>
    /// <param name="attemptedAct">The stable durable rejection label for the evaluated act.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="attemptedAct"/> is null, empty, or whitespace.</exception>
    public static LifecycleOutcome Reject(string attemptedAct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(attemptedAct);
        return new(LifecycleDecision.Reject, WorkItemStatus.Unknown, attemptedAct);
    }

    /// <summary>Creates an idempotent no-op carrying <paramref name="attemptedAct"/>.</summary>
    /// <param name="attemptedAct">The stable durable rejection label for the evaluated act.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="attemptedAct"/> is null, empty, or whitespace.</exception>
    public static LifecycleOutcome NoOp(string attemptedAct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(attemptedAct);
        return new(LifecycleDecision.NoOp, WorkItemStatus.Unknown, attemptedAct);
    }
}
