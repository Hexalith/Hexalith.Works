using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Client.Processes;
using Hexalith.EventStore.Client.Streams;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Client.Reminders;
using Hexalith.Works.Projections;
using Hexalith.Works.Runtime;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hexalith.Works.Recovery;

/// <summary>Discovers every retained Works member, including terminal and expiry-only streams.</summary>
internal sealed class WorksProcessSourceCatalog(SharedProjectionEpochCoordinator coordinator,
    ILogger<WorksProcessSourceCatalog>? logger = null, IConfiguration? configuration = null, IHostEnvironment? environment = null,
    IEventStoreGatewayClient? gateway = null, ProcessCheckpointStore? checkpoints = null,
    IOptions<WorksRecoveryOptions>? options = null, IOptions<EventStoreProcessOptions>? processes = null) : IProcessSourceCatalog, IReminderTargetCatalog
{
    private readonly SharedProjectionEpochCoordinator _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
    private readonly ILogger<WorksProcessSourceCatalog> _logger = logger ?? NullLogger<WorksProcessSourceCatalog>.Instance;

    /// <inheritdoc/>
    public Task<ProcessSourcePage> ListAsync(string? afterKey, int limit, CancellationToken cancellationToken = default)
        => ListAsync(afterKey, limit, includeRegistry: true, cancellationToken);

    /// <inheritdoc/>
    Task<ProcessSourcePage> IReminderTargetCatalog.ListAsync(string? afterKey, int limit, CancellationToken cancellationToken)
        => ListAsync(afterKey, limit, includeRegistry: false, cancellationToken);

    // A prior SDK turn must remain discoverable even if its stream subsequently disappears.
    // Probe only a new source. A missed first callback is repaired by the next periodic sweep.
    private async Task<bool> HasRegistryAsync(ProcessSource registry, bool indexed, CancellationToken token)
    {
        if (gateway is null || checkpoints is null) throw new InvalidOperationException("Registry discovery is unavailable.");
        if (!indexed)
        {
            // A complete index excludes both new and explicitly offboarded tenants. The SDK
            // reports an absent epoch by exception. Every other failure stays incomplete.
            var scope = new SharedProjectionScope(WorksReadModelKeys.StateStoreName, registry.Tenant, "work",
                WorksReadModelKeys.RuntimeFamily, ["works-runtime-v3-writer"]);
            try
            {
                if ((await _coordinator.GetStatusAsync(scope, token).ConfigureAwait(false)).IsOffboarded) return false;
            }
            catch (InvalidOperationException exception) when (exception.Message == "The shared projection has no epoch state.")
            {
                // A first request can precede projection initialization.
            }
        }
        var state = await checkpoints.GetAsync(registry, token).ConfigureAwait(false);
        if (state.Fence != 0 || state.Checkpoint != 0 || state.Status != ProcessSourceStatus.Active
            || state.PendingPlan is not null || state.FailureSequence is not null) return true;
        var request = new StreamReadRequest(registry.Tenant, registry.Domain, registry.Aggregate, 0, PageSize: 1);
        try
        {
            var page = await gateway.ReadWorkloadStreamAsync(request, token).ConfigureAwait(false);
            if (StreamReadPageValidator.ValidateAndGetNextSequence(request, page) != 1)
                throw new InvalidOperationException("Missing first Registry occurrence.");
            return true;
        }
        catch (EventStoreGatewayException error) when (error.StatusCode == 404
            && error.ReasonCode == StreamReplayReasonCodes.MissingStream)
        {
            return false;
        }
    }

    private async Task<ProcessSourcePage> ListAsync(string? afterKey, int limit, bool includeRegistry, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 256);
        long started = TimeProvider.System.GetTimestamp();
        SharedProjectionControlIndexReadResult membershipRead;
        try
        {
            membershipRead = await _coordinator.GetAvailableControlIndexTenantsAsync(
                WorksReadModelKeys.StateStoreName, WorksReadModelKeys.RuntimeControlIndex, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            WorksFailureDiagnostics.DiscoveryIncomplete(_logger, string.Empty, "control-index-" + WorksFailureDiagnostics.Category(exception));
            throw;
        }
        var sources = new SortedDictionary<string, ProcessSource>(StringComparer.Ordinal);
        bool incomplete = membershipRead.IsIncomplete;
        if (incomplete) WorksFailureDiagnostics.DiscoveryIncomplete(_logger, string.Empty, "control-index-unavailable");
        foreach (string[] batch in membershipRead.Tenants.Chunk(16))
        {
            var results = await Task.WhenAll(batch.Select(async tenant =>
            {
                try
                {
                    WorksReadModelKeys.ThrowIfReservedTenantId(tenant);
                    var scope = new SharedProjectionScope(WorksReadModelKeys.StateStoreName, tenant, "work",
                        WorksReadModelKeys.RuntimeFamily, ["works-runtime-v3-writer"]);
                    WorksRuntimeIndexes? indexes = await WorksRuntimeIndexReader.ReadDiscoveryAsync(
                        _coordinator, scope, cancellationToken).ConfigureAwait(false);
                    if (indexes is null)
                    {
                        WorksFailureDiagnostics.DiscoveryIncomplete(_logger, tenant, "projection-unavailable");
                        return (Members: Array.Empty<ProcessSource>(), Incomplete: true);
                    }

                    ProcessSource[] members = [.. indexes.Queue.MemberWorkItemIds.Select(aggregate => new ProcessSource(tenant, "work", aggregate))];
                    foreach (ProcessSource source in members) source.Validate();
                    if (members.Select(source => source.CatalogKey).Distinct(StringComparer.Ordinal).Count() != members.Length)
                        throw new InvalidOperationException("Works process source membership is duplicated.");
                    return (Members: members, Incomplete: false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception exception)
                {
                    WorksFailureDiagnostics.DiscoveryIncomplete(_logger, tenant, WorksFailureDiagnostics.Category(exception));
                    // No part of an invalid family escapes. SDK discovery retains incompleteness for retry.
                    return (Members: Array.Empty<ProcessSource>(), Incomplete: true);
                }
            })).ConfigureAwait(false);
            foreach (var result in results)
            {
                incomplete |= result.Incomplete;
                foreach (ProcessSource source in result.Members) sources.Add(source.CatalogKey, source);
            }
        }

        // A tenant's first request may name a missing parent before any work projection exists.
        // Failures probing that Registry must not hide otherwise healthy work streams.
        if (includeRegistry && environment?.IsDevelopment() == true && configuration is not null)
        {
            // All probes share the same slice. Preserve time for returning healthy work members
            // before the SDK catalog operation expires, even when a provider ignores cancellation.
            long probeStart = TimeProvider.System.GetTimestamp();
            var remainingTime = (processes?.Value ?? new EventStoreProcessOptions()).OperationTimeout
                - TimeProvider.System.GetElapsedTime(started, probeStart);
            var timeout = TimeSpan.FromTicks(Math.Max(1, Math.Min(remainingTime.Ticks / 2,
                (options?.Value ?? new WorksRecoveryOptions()).ContextReadTimeout.Ticks)));
            foreach (var batch in configuration.GetSection("Works:WorkTree:Tenants").GetChildren().Chunk(16))
            {
                var results = await Task.WhenAll(batch.Select(async tenant =>
                {
                    try
                    {
                        if (WorkTreeEventStoreAggregate.Limits(configuration, environment, tenant.Key).Quota is null)
                            return (Source: (ProcessSource?)null, Incomplete: false);
                        WorksReadModelKeys.ThrowIfReservedTenantId(tenant.Key);
                        var registry = new ProcessSource(tenant.Key, "work-tree", "registry");
                        registry.Validate();
                        bool indexed = membershipRead.Tenants.Contains(tenant.Key, StringComparer.Ordinal);
                        if (!indexed && membershipRead.IsIncomplete) return (Source: (ProcessSource?)null, Incomplete: true);
                        using var deadline = new AuthoritativeStreamReadDeadline(timeout, TimeProvider.System,
                            cancellationToken, probeStart);
                        bool exists = await deadline.ReadWithAdmissionAsync(token => HasRegistryAsync(registry, indexed, token))
                            .ConfigureAwait(false);
                        return (Source: exists ? registry : null, Incomplete: false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                    catch (Exception exception)
                    {
                        WorksFailureDiagnostics.DiscoveryIncomplete(_logger, tenant.Key, WorksFailureDiagnostics.Category(exception));
                        return (Source: (ProcessSource?)null, Incomplete: true);
                    }
                })).ConfigureAwait(false);
                foreach (var result in results)
                {
                    incomplete |= result.Incomplete;
                    if (result.Source is { } source) sources.Add(source.CatalogKey, source);
                }
            }
        }

        ProcessSource[] remaining = [.. sources.Values.Where(source => afterKey is null
            || string.CompareOrdinal(source.CatalogKey, afterKey) > 0).Take(limit + 1)];
        ProcessSource[] page = [.. remaining.Take(limit)];
        return new ProcessSourcePage(page, remaining.Length > limit ? page[^1].CatalogKey : null) { IsIncomplete = incomplete };
    }
}
