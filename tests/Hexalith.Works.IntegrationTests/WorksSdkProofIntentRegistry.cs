using System.Security.Cryptography;

using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.Server.Commands;
using Hexalith.EventStore.Server.Pipeline.Commands;
using Hexalith.Works.Routing;

namespace Hexalith.Works.IntegrationTests;

/// <summary>Fixture-only canonical semantic registry restricted to synthetic Works effects.</summary>
internal sealed class WorksSdkProofIntentRegistry(bool registryProof = false) : IIdempotencyIntentAdapterRegistry
{
    /// <inheritdoc/>
    public TrustedIdempotencyDescriptor Resolve(SubmitCommand command)
    {
        // The isolated Registry issuer must sign the server's full declared semantic intent.
        // EventStore resolves its own catalog independently and never installs this fixture for that lane.
        if (registryProof)
        {
            if (!command.Tenant.StartsWith("sdk415-tree-", StringComparison.Ordinal)
                || !(command.Domain == "work-tree" && command.AggregateId == "registry"
                || command.Domain == "work" && command.AggregateId.StartsWith("work-sdk415-", StringComparison.Ordinal)))
                throw new InvalidOperationException("The Registry proof target is outside the synthetic topology.");
            var adapter = WorksCatalogAdapters.RegistryIntents().Single(a =>
                a.CommandType == command.CommandType && a.Declaration.Route.Domain == command.Domain);
            var intent = adapter.CreateIntent(new IdempotencyIntentCommand(command.CommandType, command.Tenant,
                command.Domain, command.AggregateId, command.Payload, command.Extensions));
            return new TrustedIdempotencyDescriptor(adapter.AdapterId, adapter.OperationId, adapter.DescriptorVersion,
                new CanonicalIdempotencyIntentEncoder().Encode(adapter.AdapterId, adapter.OperationId,
                    adapter.DescriptorVersion, adapter.RetentionTier, intent), adapter.RetentionTier);
        }

        if (!command.Tenant.StartsWith("sdk415-", StringComparison.Ordinal) || command.Domain != "work"
            || !command.AggregateId.StartsWith("work-sdk415-", StringComparison.Ordinal)
            || command.CommandType is not ("ResumeWorkItem" or "ExpireWorkItem" or "CancelWorkItem"))
            throw new InvalidOperationException("Synthetic Works authority cannot admit this target.");
        return new TrustedIdempotencyDescriptor("story415-synthetic", command.CommandType, 1,
            SHA256.HashData(command.Payload), IdempotencyReplayRetentionTier.Mutation);
    }
}
