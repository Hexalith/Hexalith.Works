using Hexalith.PolymorphicSerializations;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.Events.Rejections;
using Hexalith.Works.Contracts.Ports;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.IntegrationTests;

/// <summary>
/// Shared, frozen sample of the v1 catalog (established in Story 2.2 and extended additively): one
/// instance of every decorated success event, command, and rejection event. Used by both the
/// polymorphic-resolution test (AC #5) and the
/// concrete-shape additivity guard (AC #1/#2/#3) so the two views cannot drift apart.
/// </summary>
internal static class WorkItemV1Catalog
{
    /// <summary>
    /// Envelope / transport fields owned by EventStore that must never leak into a domain payload
    /// (NFR-2 / NFR-8) — asserted absent from the concrete serialized form.
    /// </summary>
    internal static readonly string[] EnvelopeFields =
        ["messageId", "causationId", "correlationId", "userId", "metadata", "cloudEvent"];

    internal static TenantId Tenant { get; } = new("tenant-alpha");

    internal static WorkItemId Item { get; } = new("work-001");

    internal static ExecutorBinding Binding { get; } =
        new(new PartyId("party-123"), Channel.Mcp, AuthorityLevel.Coordinate);

    internal static Obligation Obligation { get; } =
        new("Prepare the first tenant-scoped work item", new ExpectationReference("expectation-ref-001"));

    internal static ParentWorkItemReference Parent { get; } = new(Tenant, new WorkItemId("parent-001"));

    /// <summary>A foreign parent used only by the cross-tenant rejection sample.</summary>
    internal static ParentWorkItemReference ForeignParent { get; } =
        new(new TenantId("tenant-beta"), new WorkItemId("parent-001"));

    internal static WorkItemId Child { get; } = new("child-001");

    internal static ConversationCorrelationId Conversation { get; } = new("conversation-456");

    internal static ConversationCorrelationId ProposedConversation { get; } = new("conversation-789");

    internal static WorkItemId Registry { get; } = new("registry");

    internal static ChildRequest Request { get; } = new(Tenant, Item, Child,
        new Obligation("  Plan child  ", new ExpectationReference("expectation-ref-001")),
        Schedule: new WorkItemSchedule(Priority.High, new DateOnly(2026, 7, 15)),
        ExecutorBinding: Binding, ConversationCorrelationId: Conversation, SuspendParentUntilChildCompletes: true);

    internal static ChildAdmission Admission { get; } = new("request-1", Request, new Unit("point"),
        ChildAdmission.ComputeDigest("request-1", Request, new Unit("point")));

    internal static string OriginalDigest => ChildAdmission.ComputeDigest("request-1", Request, null);

    internal static string ChangedDigest => ChildAdmission.ComputeDigest("request-1", Request with { SuspendParentUntilChildCompletes = false }, null);

    internal static ChildAuthorization Authorization { get; } = new(Admission, "reservation-1", 1);

    /// <summary>The full v1 catalog as base-typed payloads.</summary>
    internal static IReadOnlyList<Polymorphic> All =>
    [
        new RequestChild("request-1", Request),
        new AdmitChild("request-1", Request),
        new RecordChildConflict(Tenant, Item, "request-1", OriginalDigest, ChangedDigest),
        new ChildRequestConflicted(Item.Value, 17, Tenant, Item, "request-1", OriginalDigest, ChangedDigest),
        new ReserveWorkTreeEdge(Admission, 16),
        new AuthorizeChildCreation(Admission, 2),
        new AttachWorkTreeEdge(Authorization, 1),
        new ChildRequested("registry", 1, Tenant, Registry, "request-1", Request),
        new ChildAdmitted(Item.Value, 16, Tenant, Item, Admission),
        new EdgeReserved("registry", 2, Tenant, Registry, Admission, 16),
        new ChildCreateAuthorized("registry", 3, Tenant, Registry, Authorization),
        new EdgeAttached("registry", 4, Tenant, Registry, Authorization, 1),
        new EdgeRefused("registry", 5, Tenant, Registry, Item, Child, "request-2", Admission.Digest, "conflict"),

        // Historical success events.
        new WorkItemCreated("work-001", 1, Tenant, Item, Obligation,
            InitialEffort: new WorkItemEffort(13m, new Unit("point")), ConversationCorrelationId: Conversation),
        new WorkItemAssigned("work-001", 2, Tenant, Item, Binding),
        new WorkItemQueued("work-001", 3, Tenant, Item),
        new WorkItemClaimed("work-001", 4, Tenant, Item, Binding),
        new WorkItemSuspended("work-001", 5, Tenant, Item, [new AwaitCondition(Child)]),
        new WorkItemResumed("work-001", 6, Tenant, Item, new AwaitCondition(Child)),
        new ProgressReported("work-001", 7, Tenant, Item, 3m, new Unit("point"), "first progress"),
        new ReEstimated("work-001", 8, Tenant, Item, 13m, new Unit("point"), "new estimate"),
        new WorkItemRescheduled("work-001", 9, Tenant, Item, new WorkItemSchedule(Priority.High, new DateOnly(2026, 7, 15)), "deadline moved"),
        new WorkItemCompleted("work-001", 10, Tenant, Item),
        new WorkItemCancelled("work-001", 11, Tenant, Item),
        new WorkItemRejected("work-001", 12, Tenant, Item, Requeue: false),
        new WorkItemExpired("work-001", 13, Tenant, Item),
        new ChildSpawned("work-001", 14, Tenant, Item, Child, new Obligation("Break out child work")),
        new ConversationLinked("work-001", 15, Tenant, Item, Conversation),

        // 15 commands.
        new CreateWorkItem(Tenant, Item, "Prepare the first tenant-scoped work item"),
        new AssignWorkItem(Tenant, Item, Binding),
        new QueueWorkItem(Tenant, Item),
        new ClaimWorkItem(Tenant, Item, Binding),
        new SuspendWorkItem(Tenant, Item, [new AwaitCondition(Child)]),
        new ResumeWorkItem(Tenant, Item, new AwaitCondition(Child)),
        new ReportProgress(Tenant, Item, 3m, new Unit("point"), "first progress"),
        new ReEstimate(Tenant, Item, 13m, new Unit("point"), "new estimate"),
        new RescheduleWorkItem(Tenant, Item, new WorkItemSchedule(Priority.High, new DateOnly(2026, 7, 15)), "deadline moved"),
        new CompleteWorkItem(Tenant, Item),
        new CancelWorkItem(Tenant, Item),
        new RejectWorkItem(Tenant, Item),
        new ExpireWorkItem(Tenant, Item),
        new SpawnChild(Tenant, Item, Child, "Break out child work", SuspendParentUntilChildCompletes: true),
        new LinkConversation(Tenant, Item, Conversation),

        // 10 rejection events.
        new WorkItemTransitionRejected(Tenant, Item, WorkItemStatus.Created, "Assign"),
        new WorkItemProgressRejected(Tenant, Item, "Progress unit must match the established effort unit."),
        new WorkItemReEstimateRejected(Tenant, Item, "Re-estimate unit must match the established effort unit."),
        new WorkItemInitialEffortRejected(Tenant, Item, 3m),
        new WorkItemCannotBeCreatedWithoutObligation(Tenant, Item),
        new WorkItemCannotReferenceParentFromAnotherTenant(Tenant, Item, ForeignParent),
        new WorkItemCannotReferenceSecondParent(Tenant, Item, Parent, new ParentWorkItemReference(Tenant, new WorkItemId("parent-002"))),
        new WorkItemTreeCycleRejected(Tenant, Item, Parent, Item),
        new WorkItemTreeDepthExceeded(Tenant, Item, Parent, 32, 33),
        new WorkItemConversationLinkRejected(Tenant, Item, Conversation, ProposedConversation),
    ];
}
