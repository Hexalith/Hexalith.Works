using System.Collections.Immutable;

using Hexalith.EventStore.Contracts.Effects;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Contracts.State;

/// <summary>Tenant Registry fold. Outstanding reservations constrain shape but never grant attachment.</summary>
public sealed class WorkTreeState
{
    /// <summary>Gets the only supported aggregate address.</summary>
    public const string Registry = "registry";

    /// <summary>Gets the established tenant.</summary>
    public TenantId? TenantId { get; private set; }

    /// <summary>Gets the current domain ordinal.</summary>
    public long Sequence { get; private set; }

    /// <summary>Gets the immutable request evidence in arrival order.</summary>
    public IReadOnlyList<ChildRequested> Requests { get; private set; } = [];

    /// <summary>Gets all exclusive reservations, including those subsequently attached.</summary>
    public ImmutableDictionary<string, EdgeReserved> Reservations { get; private set; } = [];

    /// <summary>Gets the active authorization for each Creating child.</summary>
    public ImmutableDictionary<string, ChildCreateAuthorized> Creating { get; private set; } = [];

    /// <summary>Gets the sole authoritative relationships indexed by child.</summary>
    public ImmutableDictionary<string, EdgeAttached> Attached { get; private set; } = [];

    /// <summary>Gets the last issued tenant fence.</summary>
    public long LastFence { get; private set; }

    /// <summary>Gets recorded refusal dispositions.</summary>
    public IReadOnlyList<EdgeRefused> Refusals { get; private set; } = [];

    /// <summary>Validates an individual Registry payload before applying any state.</summary>
    public static bool IsValid(IWorkTreeEvent fact) => fact is
        { AggregateId: Registry, WorkItemId.Value: Registry, TenantId: not null, Sequence: > 0 }
        && fact.TenantId.Value is not ("tenants" or "unidentified")
        && fact switch
        {
            ChildRequested e => !string.IsNullOrWhiteSpace(e.RequestId) && e.Request?.IsValid() == true
                && e.Request.TenantId == e.TenantId,
            EdgeReserved e => e.ParentAdmissionSequence > 0 && e.Admission?.IsValid() == true
                && e.Admission.Request.TenantId == e.TenantId,
            ChildCreateAuthorized e => e.Authorization?.IsValid() == true
                && e.Authorization.Admission.Request.TenantId == e.TenantId,
            EdgeAttached e => e.ChildCreationSequence > 0 && e.Authorization?.IsValid() == true
                && e.Authorization.Admission.Request.TenantId == e.TenantId,
            EdgeRefused e => e.Parent is not null && e.Child is not null && !string.IsNullOrWhiteSpace(e.RequestId)
                && EffectIdentityCodec.IsMessageId("wrk-" + e.RequestDigest)
                && e.Reason is "conflict" or "owner" or "cycle" or "depth" or "quota" or "inadmissible" or "size"
                && (e.OriginalDigest is null || (e.Reason == "conflict" && e.OriginalDigest != e.RequestDigest
                    && EffectIdentityCodec.IsMessageId("wrk-" + e.OriginalDigest))),
            _ => false,
        };

    /// <summary>Checks ownership, cycles and depth including the subtree being moved under the parent.</summary>
    public string? Refusal(ChildRequest request, int? quota, int maxDepth = 32)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.IsValid() || (TenantId is not null && TenantId != request.TenantId)) return "inadmissible";
        if (Reservations.ContainsKey(request.Child.Value)) return "owner";
        if (quota is null or <= 0 || Reservations.Count >= quota.Value) return "quota";

        WorkItemId ancestor = request.Parent;
        int depth = 2;
        while (Reservations.TryGetValue(ancestor.Value, out EdgeReserved? edge))
        {
            ancestor = edge.Admission.Request.Parent;
            if (ancestor == request.Child || depth > Reservations.Count + 1) return "cycle";
            depth++;
        }

        var children = Reservations.Values.ToLookup(edge => edge.Admission.Request.Parent, edge => edge.Admission.Request.Child);
        Queue<(WorkItemId Child, int Depth)> pending = new();
        pending.Enqueue((request.Child, depth));
        while (pending.TryDequeue(out var node))
        {
            if (node.Depth > maxDepth) return "depth";
            foreach (WorkItemId child in children[node.Child]) pending.Enqueue((child, checked(node.Depth + 1)));
        }
        return null;
    }

    /// <summary>Replays any known Registry fact, refusing unsupported state transitions.</summary>
    public void Replay(IWorkTreeEvent fact)
    {
        switch (fact)
        {
            case ChildRequested requested: Apply(requested); break;
            case EdgeReserved reserved: Apply(reserved); break;
            case ChildCreateAuthorized authorized: Apply(authorized); break;
            case EdgeAttached attached: Apply(attached); break;
            case EdgeRefused refused: Apply(refused); break;
            default: throw new InvalidOperationException("Unsupported Registry transition.");
        }
    }

    /// <summary>Replays the original request once per parent and stable request key.</summary>
    public void Apply(ChildRequested fact)
    {
        ArgumentNullException.ThrowIfNull(fact);
        Validate(fact);
        Ensure(!Requests.Any(e => e.Request.Parent == fact.Request.Parent && e.RequestId == fact.RequestId));
        Requests = [.. Requests, fact];
        Advance(fact);
    }

    /// <summary>Reserves only from an exact matching request, with no possible competing edge.</summary>
    public void Apply(EdgeReserved fact)
    {
        ArgumentNullException.ThrowIfNull(fact);
        Validate(fact);
        ChildRequest request = fact.Admission.Request;
        Ensure(Requests.Any(e => e.RequestId == fact.Admission.RequestId && e.Request == request)
            && !Refusals.Any(e => e.Parent == request.Parent && e.RequestId == fact.Admission.RequestId && e.Reason != "conflict")
            && Refusal(request, int.MaxValue, int.MaxValue) is null);
        Reservations = Reservations.Add(request.Child.Value, fact);
        Advance(fact);
    }

    /// <summary>Advances exactly one reservation to Creating with a fresh fence.</summary>
    public void Apply(ChildCreateAuthorized fact)
    {
        ArgumentNullException.ThrowIfNull(fact);
        Validate(fact);
        ChildAuthorization authorization = fact.Authorization;
        string child = authorization.Admission.Request.Child.Value;
        Ensure(authorization.FencingToken > LastFence && !Attached.ContainsKey(child) && !Creating.ContainsKey(child)
            && Reservations.TryGetValue(child, out EdgeReserved? edge) && edge.Admission == authorization.Admission
            && !Creating.Values.Any(e => e.Authorization.ReservationId == authorization.ReservationId)
            && !Attached.Values.Any(e => e.Authorization.ReservationId == authorization.ReservationId));
        Creating = Creating.Add(child, fact);
        LastFence = authorization.FencingToken;
        Advance(fact);
    }

    /// <summary>Moves the exact authorized tuple from Creating to Attached.</summary>
    public void Apply(EdgeAttached fact)
    {
        ArgumentNullException.ThrowIfNull(fact);
        Validate(fact);
        string child = fact.Authorization.Admission.Request.Child.Value;
        Ensure(Creating.TryGetValue(child, out ChildCreateAuthorized? current) && current.Authorization == fact.Authorization);
        Attached = Attached.Add(child, fact);
        Creating = Creating.Remove(child);
        Advance(fact);
    }

    /// <summary>Remembers refused requests without introducing topology.</summary>
    public void Apply(EdgeRefused fact)
    {
        ArgumentNullException.ThrowIfNull(fact);
        Validate(fact);
        if (fact.OriginalDigest is not null)
        {
            Ensure(OriginalDigest(fact.Parent, fact.RequestId) == fact.OriginalDigest
                && !Refusals.Any(e => e.Parent == fact.Parent && e.RequestId == fact.RequestId && e.RequestDigest == fact.RequestDigest));
        }
        Refusals = [.. Refusals, fact];
        Advance(fact);
    }

    /// <summary>Looks up the original caller input without resolving the parent Unit again.</summary>
    public string? OriginalDigest(WorkItemId parent, string requestId)
        => Requests.SingleOrDefault(e => e.Request.Parent == parent && e.RequestId == requestId) is { } original
            ? ChildAdmission.ComputeDigest(requestId, original.Request, null)
            : Refusals.FirstOrDefault(e => e.Parent == parent && e.RequestId == requestId)?.RequestDigest;

    private void Validate(IWorkTreeEvent fact) => Ensure(IsValid(fact)
        && (TenantId is null || TenantId == fact.TenantId) && fact.Sequence == checked(Sequence + 1));

    private void Advance(IWorkTreeEvent fact)
    {
        Sequence = fact.Sequence;
        TenantId = fact.TenantId;
    }

    private static void Ensure(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Inconsistent work-tree Registry evidence.");
    }
}
