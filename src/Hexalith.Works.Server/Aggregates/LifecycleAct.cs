namespace Hexalith.Works.Server.Aggregates;

/// <summary>
/// The work-item command acts governed by the <see cref="WorkItemLifecycle"/> policy table, one per
/// command in the v1 catalog.
/// </summary>
internal enum LifecycleAct
{
    /// <summary>Assigns or rebinds an executor via <c>AssignWorkItem</c>.</summary>
    Assign,

    /// <summary>Places a work item into the shared pool via <c>QueueWorkItem</c>.</summary>
    Queue,

    /// <summary>Claims a work item into <c>InProgress</c> via <c>ClaimWorkItem</c>.</summary>
    Claim,

    /// <summary>Suspends active work on one or more await conditions via <c>SuspendWorkItem</c>.</summary>
    Suspend,

    /// <summary>Resumes suspended work on a matching await condition via <c>ResumeWorkItem</c>.</summary>
    Resume,

    /// <summary>Explicitly completes work via <c>CompleteWorkItem</c>.</summary>
    Complete,

    /// <summary>Terminally cancels work via <c>CancelWorkItem</c>.</summary>
    Cancel,

    /// <summary>Declines assigned work (requeueing or terminally rejecting) via <c>RejectWorkItem</c>.</summary>
    Reject,

    /// <summary>Terminally expires work via <c>ExpireWorkItem</c>.</summary>
    Expire,

    /// <summary>Creates a new work item from pre-creation state via <c>CreateWorkItem</c>.</summary>
    CreateWorkItem,

    /// <summary>Spawns a child work item (optionally suspending an in-progress parent) via <c>SpawnChild</c>.</summary>
    SpawnChild,

    /// <summary>Reports progress against an in-progress work item via <c>ReportProgress</c>.</summary>
    ReportProgress,

    /// <summary>Replaces the estimated effort on a live work item via <c>ReEstimate</c>.</summary>
    ReEstimate,

    /// <summary>Replaces the schedule on a live work item via <c>RescheduleWorkItem</c>.</summary>
    RescheduleWorkItem,

    /// <summary>Links a conversation correlation reference on a live work item via <c>LinkConversation</c>.</summary>
    LinkConversation,
}
