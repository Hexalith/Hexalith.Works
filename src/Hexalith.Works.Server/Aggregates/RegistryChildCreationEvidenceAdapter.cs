using System.Text.Json;

using Hexalith.EventStore.Contracts.Effects;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Serialization;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Server.Aggregates;

/// <summary>Works codec and reducer for the EventStore server's receipt-miss creation check.</summary>
public sealed class RegistryChildCreationEvidenceAdapter : IRegistryChildCreationEvidenceAdapter
{
    /// <inheritdoc/>
    public RegistryChildCreation? ReadCommand(ReadOnlyMemory<byte> commandPayload)
    {
        try
        {
            var command = JsonSerializer.Deserialize<CreateWorkItem>(commandPayload.Span, EventStorePayloadSerialization.Options);
            return command?.Authorization is { } proof && proof.Matches(command) ? Tuple(proof) : null;
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public RegistryChildCreation? ReadAuthorization(ProjectionEventDto authorization)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        try
        {
            return Decode(authorization) is ChildCreateAuthorized fact && WorkTreeState.IsValid(fact)
                ? Tuple(fact.Authorization) : null;
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public (RegistryChildCreation Creation, long AuthorizationSequence)? FoldCreating(
        IReadOnlyList<ProjectionEventDto> history, string child)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentException.ThrowIfNullOrWhiteSpace(child);
        var state = new WorkTreeState();
        long position = 0;
        long authorizationSequence = 0;
        foreach (ProjectionEventDto dto in history)
        {
            if (dto is null || dto.SequenceNumber != ++position)
                throw new InvalidOperationException("Incomplete Registry history.");
            IWorkTreeEvent fact = Decode(dto);
            state.Replay(fact);
            if (fact is ChildCreateAuthorized authorized && authorized.Authorization.Admission.Request.Child.Value == child)
                authorizationSequence = dto.SequenceNumber;
        }
        return state.Creating.TryGetValue(child, out ChildCreateAuthorized? current)
            ? (Tuple(current.Authorization), authorizationSequence) : null;
    }

    private static RegistryChildCreation Tuple(ChildAuthorization authorization)
    {
        ChildRequest request = authorization.Admission.Request;
        return new(request.TenantId.Value, request.Parent.Value, request.Child.Value,
            authorization.ReservationId, authorization.FencingToken, authorization.Admission.Digest);
    }

    private static IWorkTreeEvent Decode(ProjectionEventDto dto)
    {
        Type? type = dto.EventTypeName?.Split('.').Last() switch
        {
            nameof(ChildRequested) => typeof(ChildRequested),
            nameof(EdgeReserved) => typeof(EdgeReserved),
            nameof(ChildCreateAuthorized) => typeof(ChildCreateAuthorized),
            nameof(EdgeAttached) => typeof(EdgeAttached),
            nameof(EdgeRefused) => typeof(EdgeRefused),
            _ => null,
        };
        if (type is null || (dto.EventTypeName != type.Name && dto.EventTypeName != type.FullName)
            || dto.SequenceNumber <= 0 || !string.Equals(dto.SerializationFormat, "json", StringComparison.OrdinalIgnoreCase)
            || dto.MetadataVersion is not (null or 1) || dto.StoredPayloadVersion is not (null or 1)
            || JsonSerializer.Deserialize(dto.Payload, type, EventStorePayloadSerialization.Options) is not IWorkTreeEvent fact)
            throw new InvalidOperationException("Unsupported Registry evidence.");
        return fact;
    }
}
