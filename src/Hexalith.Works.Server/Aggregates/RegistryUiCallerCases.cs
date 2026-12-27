using ByteAether.Ulid;

using Hexalith.EventStore.Contracts.Effects;
using Hexalith.PolymorphicSerializations;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Server.Aggregates;

/// <summary>Proposal 1 caller inputs for two isolated starts under a single ordinary subject.</summary>
public sealed class RegistryUiCallerCases
{
    /// <summary>Reserved Development tenant.</summary>
    public const string Tenant = "sdk415-tree-q131-01";

    private readonly string _subject;
    private readonly ExecutorBinding _binding;

    /// <summary>Binds both starts to the same ordinary executor.</summary>
    public RegistryUiCallerCases(string subject)
    {
        try
        {
            _binding = new(new PartyId(subject), Channel.Cli, AuthorityLevel.Contribute);
        }
        catch (ArgumentException)
        {
            // PartyId diagnostics can include the supplied identity.
            throw new ArgumentException("Invalid Registry caller subject.", nameof(subject));
        }
        _subject = subject;
    }

    /// <summary>Returns the five ordered public steps followed by excluded operations and both parented forms.</summary>
    public IReadOnlyList<RegistryUiCallerCase> ForStart(int start)
    {
        if (start is not (1 or 2))
            throw new ArgumentOutOfRangeException(nameof(start));

        string prefix = start == 1 ? "q131-s1-" : "q131-s2-";
        var tenant = new TenantId(Tenant);
        var task = new WorkItemId(prefix + "task");
        var parent = new WorkItemId(prefix + "parent");
        var child = new WorkItemId(prefix + "child");
        var unit = new Unit("point");
        var effort = new WorkItemEffort(3, unit);
        var request = new ChildRequest(tenant, parent, child, new("Qualification child"),
            SuspendParentUntilChildCompletes: false);
        string key = Ulid.New().ToString();
        var admission = new ChildAdmission(key, request, unit, ChildAdmission.ComputeDigest(key, request, unit));
        // The second Registry envelope reserves the first and only edge in this isolated start.
        var reservation = new EffectIdentity(Tenant, "work-tree", "registry", 2, EffectKindCatalog.Registry,
            "work-tree", "registry", EffectKindCatalog.PrimaryTargetOrdinal);
        var proof = new ChildAuthorization(admission, EffectIdentityCodec.ComputeEffectId(reservation), 1);
        var create = new CreateWorkItem(tenant, child, request.Obligation.Description, Parent: new(tenant, parent));

        RegistryUiCallerCase Work(WorkItemId target, Polymorphic payload, bool allow = false) =>
            new(_subject, Ulid.New().ToString(), "work", target.Value, payload, allow, allow);
        RegistryUiCallerCase Tree(Polymorphic payload) =>
            new(_subject, Ulid.New().ToString(), "work-tree", "registry", payload, false, false);

        return [
            Work(task, new CreateWorkItem(tenant, task, "Qualification task", effort), true),
            Work(task, new AssignWorkItem(tenant, task, _binding), true),
            Work(task, new ClaimWorkItem(tenant, task, _binding), true),
            Work(parent, new CreateWorkItem(tenant, parent, "Qualification parent", effort), true),
            new(_subject, key, "work-tree", "registry", new RequestChild(key, request), true, true),

            Work(task, new QueueWorkItem(tenant, task)),
            Work(task, new SuspendWorkItem(tenant, task, [new AwaitCondition(child)])),
            Work(task, new ResumeWorkItem(tenant, task, new AwaitCondition(child))),
            Work(task, new CompleteWorkItem(tenant, task)),
            Work(task, new ReportProgress(tenant, task, 1, unit)),
            Work(task, new ReEstimate(tenant, task, 5, unit)),
            Work(task, new RescheduleWorkItem(tenant, task, new WorkItemSchedule(Priority.High))),
            Work(task, new LinkConversation(tenant, task, new ConversationCorrelationId(prefix + "conversation"))),
            Work(task, new CancelWorkItem(tenant, task)),
            Work(task, new RejectWorkItem(tenant, task)),
            Work(task, new ExpireWorkItem(tenant, task)),
            Work(parent, new AdmitChild(key, request)),
            Work(parent, new RecordChildConflict(tenant, parent, key, ChildAdmission.ComputeDigest(key, request, null),
                ChildAdmission.ComputeDigest(key, request with { Unit = unit }, null))),
            Tree(new ReserveWorkTreeEdge(admission, 2)),
            Tree(new AuthorizeChildCreation(admission, 2)),
            Tree(new AttachWorkTreeEdge(proof, 1)),
            Work(parent, new SpawnChild(tenant, parent, child, request.Obligation.Description) { Authorization = proof }),
            Work(child, create) with { ExpectedAddress = true },
            Work(child, create with { Authorization = proof }) with { ExpectedAddress = true },
        ];
    }
}
