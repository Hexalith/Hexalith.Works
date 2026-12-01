namespace Hexalith.Works.Server.Aggregates;

/// <summary>The kind of outcome a lifecycle transition decision produces.</summary>
internal enum LifecycleDecision
{
    /// <summary>The transition is illegal from the current status; refuse with a rejection event. Default fails closed.</summary>
    Reject = 0,

    /// <summary>The transition is legal; the item moves to (or remains at) the paired target status.</summary>
    Accept = 1,

    /// <summary>An idempotent duplicate of the command; acknowledge with no state change.</summary>
    NoOp = 2,
}
