using Hexalith.EventStore.Client.Aggregates;
using Hexalith.EventStore.Client.Attributes;
using Hexalith.EventStore.Client.Effects;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Effects;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.DomainService;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Projections;
using Hexalith.Works.Recovery;
using Hexalith.Works.Server.Aggregates;

namespace Hexalith.Works;

/// <summary>Serializes all topology decisions at the tenant's work-tree/registry address.</summary>
[EventStoreDomain("work-tree")]
public sealed class WorkTreeEventStoreAggregate : EventStoreAggregate<WorkTreeState>, IDomainCommandPayloadInventory
{
    /// <inheritdoc/>
    public IReadOnlyList<Type> CommandPayloadTypes { get; } = Array.AsReadOnly<Type>(
        [typeof(RequestChild), typeof(ReserveWorkTreeEdge), typeof(AuthorizeChildCreation), typeof(AttachWorkTreeEdge)]);

    private readonly IConfiguration? _configuration;
    private readonly IHostEnvironment? _environment;

    /// <summary>For SDK convention discovery only. No tenant is admitted without Platform policy.</summary>
    public WorkTreeEventStoreAggregate() { }

    /// <summary>Resolves the trusted tenant policy supplied by Platform.</summary>
    public WorkTreeEventStoreAggregate(IConfiguration configuration, IHostEnvironment environment)
        => (_configuration, _environment) = (configuration, environment);

    /// <summary>Public intake records a request, never a reservation.</summary>
    public DomainResult Handle(RequestChild command, WorkTreeState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);
        Validate(command.Request, state, envelope);
        if (TrustedEffectOriginScope.Current is not null || Limits(_configuration, _environment, envelope.TenantId).Quota is null)
            throw new UnauthorizedAccessException("Registry intake is unavailable.");
        return WorkTreeAggregate.Request(command, state ?? new());
    }

    /// <summary>Arbitrates a committed parent admission with current tenant limits.</summary>
    public DomainResult Handle(ReserveWorkTreeEdge command, WorkTreeState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);
        Validate(command.Admission.Request, state, envelope);
        RequireOrigin<ReserveWorkTreeEdge>(envelope, command.Admission.Request.Parent.Value, command.ParentAdmissionSequence);
        var limits = Limits(_configuration, _environment, envelope.TenantId);
        return WorkTreeAggregate.Reserve(command, state ?? new(), limits.Quota, limits.Depth);
    }

    /// <summary>Authorizes the exact reservation without calling back into the held Registry turn.</summary>
    public static DomainResult Handle(AuthorizeChildCreation command, WorkTreeState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);
        Validate(command.Admission.Request, state, envelope);
        RequireOrigin<AuthorizeChildCreation>(envelope, WorkTreeState.Registry, command.ReservationSequence);
        return WorkTreeAggregate.Authorize(command, state ?? new());
    }

    /// <summary>Attaches only from the committed child occurrence.</summary>
    public static DomainResult Handle(AttachWorkTreeEdge command, WorkTreeState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);
        ChildRequest request = command.Authorization.Admission.Request;
        Validate(request, state, envelope);
        RequireOrigin<AttachWorkTreeEdge>(envelope, request.Child.Value, command.ChildCreationSequence);
        return WorkTreeAggregate.Attach(command, state ?? new());
    }

    /// <summary>Only the Development preview can admit configured tenants until the per-tenant cutover.</summary>
    internal static (int? Quota, int Depth) Limits(IConfiguration? configuration, IHostEnvironment? environment, string tenant)
    {
        if (environment?.IsDevelopment() != true || configuration is null)
            return (null, 32);
        var policy = configuration.GetSection("Works:WorkTree");
        var entry = policy.GetSection("Tenants").GetChildren().SingleOrDefault(section => section.Key == tenant);
        int depth = entry?.GetValue<int?>("MaxDepth") ?? policy.GetValue<int?>("DefaultMaxDepth") ?? 32;
        int? quota = entry?.GetValue<int?>("TopologyQuota");
        return (depth > 0 && quota > 0 ? quota : null, depth);
    }

    /// <summary>The SDK authenticates the envelope digest and transport. Works restricts the admitted leg.</summary>
    internal static void RequireOrigin<T>(CommandEnvelope envelope, string source = WorkTreeState.Registry, long? occurrence = null)
    {
        TrustedEffectOrigin? origin = TrustedEffectOriginScope.Current;
        if (origin is null || origin.Workload != WorksEffectPurposes.Workload || origin.CommandType != typeof(T).Name
            || origin.Identity.EffectKind != EffectKindCatalog.Registry || origin.Identity.SourceAggregate != source
            || origin.Identity.SourceDomain != (typeof(T) == typeof(ReserveWorkTreeEdge) || typeof(T) == typeof(AttachWorkTreeEdge)
                ? "work" : "work-tree")
            || (occurrence.HasValue && origin.Identity.SourceEnvelopeSequence != occurrence)
            || origin.Identity.Tenant != envelope.TenantId || origin.Identity.TargetDomain != envelope.Domain
            || origin.Identity.TargetAggregate != envelope.AggregateId || origin.CausationId != envelope.CausationId
            || origin.CommandType != envelope.CommandType || origin.Identity.SourceEnvelopeSequence <= 0
            || origin.Identity.Ordinal != EffectKindCatalog.PrimaryTargetOrdinal
            || origin.Purpose != WorksEffectPurposes.ForCommand(origin.Identity, origin.CommandType))
            throw new UnauthorizedAccessException("Registry effect origin denied.");
    }

    private static void Validate(ChildRequest request, WorkTreeState? state, CommandEnvelope envelope)
    {
        WorksReadModelKeys.ThrowIfReservedTenantId(envelope.TenantId);
        if (envelope.Domain != "work-tree" || envelope.AggregateId != WorkTreeState.Registry
            || request?.TenantId?.Value != envelope.TenantId || (state?.TenantId is not null && state.TenantId != request.TenantId))
            throw new UnauthorizedAccessException("Registry identity denied.");
    }
}
