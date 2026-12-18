using Hexalith.EventStore.Client.Effects;
using Hexalith.EventStore.Contracts.Effects;
using Hexalith.EventStore.DomainService;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Recovery;

namespace Hexalith.Works.Runtime;

/// <summary>Checks parent effects against committed Registry facts before dispatching to the item.</summary>
internal sealed class WorksRegistryAdmission(WorksSourceStreamReader streams, IConfiguration configuration, IHostEnvironment environment)
    : IDomainServiceAdmissionStage
{
    /// <inheritdoc/>
    public string Name => "works-registry";

    /// <inheritdoc/>
    public async Task<DomainServiceAdmissionResult> EvaluateAsync(DomainServiceAdmissionContext context,
        CancellationToken cancellationToken)
    {
        var command = context.Command;
        TrustedEffectOrigin? origin = TrustedEffectOriginScope.Current;
        if ((command.Domain == "work-tree" || origin?.Identity.EffectKind == EffectKindCatalog.Registry)
            && WorkTreeEventStoreAggregate.Limits(configuration, environment, command.TenantId).Quota is null)
            throw new UnauthorizedAccessException("Registry admission is unavailable.");

        // Never read a held Registry turn. EventStore separately fences child creation on receipt misses.
        if (command.Domain == "work" && command.CommandType is nameof(AdmitChild) or nameof(SpawnChild))
        {
            if (command.CommandType == nameof(AdmitChild))
                WorkTreeEventStoreAggregate.RequireOrigin<AdmitChild>(command);
            else
                WorkTreeEventStoreAggregate.RequireOrigin<SpawnChild>(command);
            if (origin is null
                || !await streams.MatchesEffectAsync(origin.Identity, origin.CausationId, command.CommandType,
                    command.Payload, cancellationToken).ConfigureAwait(false))
                throw new UnauthorizedAccessException("Registry parent occurrence denied.");
        }
        return DomainServiceAdmissionResult.Accepted();
    }
}
