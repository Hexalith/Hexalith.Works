using Hexalith.EventStore.Contracts.Effects;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Server.Aggregates;

/// <summary>Pure decisions for a serialized tenant Registry. The host must authenticate every internal source occurrence.</summary>
public static class WorkTreeAggregate
{
    private static readonly WorkItemId _registry = new(WorkTreeState.Registry);

    /// <summary>Starts parent admission once per request. A fresh identical Attached pair needs no second act.</summary>
    public static DomainResult Request(RequestChild command, WorkTreeState state)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.RequestId);
        ChildRequest request = command.Request;
        ArgumentNullException.ThrowIfNull(request);
        EnsureScope(state, request);
        ChildRequested? prior = state.Requests.SingleOrDefault(e =>
            e.Request.Parent == request.Parent && e.RequestId == command.RequestId);
        if (prior?.Request == request) return DomainResult.NoOp();
        bool reused = prior is not null || state.Refusals.Any(e => e.Parent == request.Parent && e.RequestId == command.RequestId);
        state.Attached.TryGetValue(request.Child.Value, out EdgeAttached? edge);
        if (!reused && edge?.Authorization.Admission.Request == request) return DomainResult.NoOp();
        // An unsupported key cannot be retained even in an initial refusal. A later
        // change under that key would require an undeliverable parent command.
        if (!RegistryEffectEvidence.FitsConflict(command.RequestId, request))
            throw new UnauthorizedAccessException("Unsupported Registry request key.");
        if (reused) return Refuse(state, command.RequestId, request, "conflict");
        if (!request.IsValid()) return Refuse(state, command.RequestId, request, "inadmissible");
        if (!RegistryEffectEvidence.FitsIntake(command.RequestId, request))
            return Refuse(state, command.RequestId, request, "size");
        if (edge is not null) return Refuse(state, command.RequestId, request, "owner");
        return DomainResult.Success([new ChildRequested(_registry.Value, checked(state.Sequence + 1), request.TenantId,
            _registry, command.RequestId, request)]);
    }

    /// <summary>Arbitrates a committed admission against all outstanding and Attached edges using trusted limits.</summary>
    public static DomainResult Reserve(ReserveWorkTreeEdge command, WorkTreeState state, int? quota, int maxDepth = 32)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(state);
        if (command.ParentAdmissionSequence <= 0 || command.Admission?.IsValid() != true)
            throw new InvalidOperationException("Invalid child admission evidence.");
        ChildAdmission admission = command.Admission;
        ChildRequest request = admission.Request;
        EnsureScope(state, request);
        if (!state.Requests.Any(e => e.RequestId == admission.RequestId && e.Request == request))
            throw new InvalidOperationException("No matching Registry request.");
        if (state.Refusals.Any(e => e.Parent == request.Parent && e.RequestId == admission.RequestId && e.Reason != "conflict"))
            return DomainResult.NoOp();
        if (state.Reservations.TryGetValue(request.Child.Value, out EdgeReserved? current)
            && current.Admission == admission && current.ParentAdmissionSequence == command.ParentAdmissionSequence)
            return DomainResult.NoOp();
        if (state.Refusal(request, quota, maxDepth) is { } reason)
            return Refuse(state, admission.RequestId, request, reason);
        return DomainResult.Success([new EdgeReserved(_registry.Value, checked(state.Sequence + 1), request.TenantId,
            _registry, admission, command.ParentAdmissionSequence)]);
    }

    /// <summary>Issues a deterministic reservation ID and monotonically increasing fence from one reservation occurrence.</summary>
    public static DomainResult Authorize(AuthorizeChildCreation command, WorkTreeState state)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(state);
        if (command.ReservationSequence <= 0 || command.Admission?.IsValid() != true
            || !state.Reservations.TryGetValue(command.Admission.Request.Child.Value, out EdgeReserved? edge)
            || edge.Admission != command.Admission)
            throw new InvalidOperationException("No matching Registry reservation.");
        string child = edge.Admission.Request.Child.Value;
        if (state.Creating.ContainsKey(child) || state.Attached.ContainsKey(child)) return DomainResult.NoOp();
        var identity = new EffectIdentity(edge.TenantId.Value, "work-tree", _registry.Value, command.ReservationSequence,
            EffectKindCatalog.Registry, "work-tree", _registry.Value, EffectKindCatalog.PrimaryTargetOrdinal);
        var authorization = new ChildAuthorization(command.Admission, EffectIdentityCodec.ComputeEffectId(identity),
            checked(state.LastFence + 1));
        return DomainResult.Success([new ChildCreateAuthorized(_registry.Value, checked(state.Sequence + 1),
            edge.TenantId, _registry, authorization)]);
    }

    /// <summary>Accepts only creation proof translated from the exact committed child envelope.</summary>
    public static DomainResult Attach(AttachWorkTreeEdge command, WorkTreeState state)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(state);
        if (command.ChildCreationSequence <= 0 || command.Authorization?.IsValid() != true)
            throw new InvalidOperationException("Invalid child creation evidence.");
        string child = command.Authorization.Admission.Request.Child.Value;
        if (state.Attached.TryGetValue(child, out EdgeAttached? prior) && prior.Authorization == command.Authorization
            && prior.ChildCreationSequence == command.ChildCreationSequence)
            return DomainResult.NoOp();
        if (!state.Creating.TryGetValue(child, out ChildCreateAuthorized? current) || current.Authorization != command.Authorization)
            throw new InvalidOperationException("Child evidence does not match the Creating reservation.");
        return DomainResult.Success([new EdgeAttached(_registry.Value, checked(state.Sequence + 1), current.TenantId, _registry,
            command.Authorization, command.ChildCreationSequence)]);
    }

    private static void EnsureScope(WorkTreeState state, ChildRequest request)
    {
        if (request.TenantId is null || request.TenantId.Value is "tenants" or "unidentified"
            || request.Child is null || request.Parent is null || (state.TenantId is not null && state.TenantId != request.TenantId))
            throw new InvalidOperationException("Invalid Registry scope.");
    }

    private static DomainResult Refuse(WorkTreeState state, string requestId, ChildRequest request, string reason)
    {
        string digest = ChildAdmission.ComputeDigest(requestId, request, null);
        if (state.Refusals.Any(e => e.Parent == request.Parent && e.RequestId == requestId && e.RequestDigest == digest))
            return DomainResult.NoOp();
        var refusal = new EdgeRefused(_registry.Value, checked(state.Sequence + 1), request.TenantId, _registry,
            request.Parent, request.Child, requestId, digest, reason)
        {
            OriginalDigest = reason == "conflict" ? state.OriginalDigest(request.Parent, requestId) : null,
        };
        return DomainResult.Success([refusal]);
    }
}
