using Hexalith.EventStore.Client.Processes;
using Hexalith.EventStore.Client.Reminders;
using Hexalith.EventStore.Contracts.Effects;

namespace Hexalith.Works.Recovery;

/// <summary>Obtains a fresh delegation from the host authority for each exact process submission.</summary>
internal sealed class WorksProcessDelegationProvider(IReminderDelegationTokenProvider? authority = null,
    WorksSourceStreamReader? streams = null, IConfiguration? configuration = null, IHostEnvironment? environment = null) : IProcessDelegationProvider
{
    /// <inheritdoc/>
    public async Task<TrustedEffectContext> CreateAsync(TrustedEffectSubmission submission, string causationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(submission);
        ArgumentException.ThrowIfNullOrWhiteSpace(causationId);
        string purpose = WorksEffectPurposes.ForCommand(submission.Identity, submission.CommandType);
        if (submission.Identity.EffectKind == EffectKindCatalog.Registry)
        {
            // Retained plans can outlive a worker. Recreate the command from the source before signing it.
            EffectIdentity identity = submission.Identity;
            if (streams is null || WorkTreeEventStoreAggregate.Limits(configuration, environment, identity.Tenant).Quota is null
                || submission.MessageId != EffectIdentityCodec.ComputeMessageId(identity)
                || submission.IdempotencyKey != submission.MessageId)
                throw new InvalidOperationException("Registry delegation is unavailable for this occurrence.");
            if (!await streams.MatchesEffectAsync(identity, causationId, submission.CommandType, submission.CommandPayload,
                cancellationToken).ConfigureAwait(false))
                throw new InvalidOperationException("Registry delegation differs from the committed occurrence.");
        }
        if (authority is null) throw new InvalidOperationException("Works delegated effect authority is not configured.");
        string? token = await authority.GetDelegationTokenAsync(new ReminderDelegationRequest(
            submission, WorksEffectPurposes.Workload, purpose, causationId), cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token)) throw new InvalidOperationException("Works delegated effect authority is unavailable.");
        return new TrustedEffectContext(WorksEffectPurposes.Workload, purpose, causationId, token);
    }
}
