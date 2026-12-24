using System.Text.Json;

using Hexalith.EventStore.Contracts.Commands;
using Hexalith.PolymorphicSerializations;

namespace Hexalith.Works.Server.Aggregates;

/// <summary>In-memory ordinary input and independent expectations. Never persist the input as evidence.</summary>
/// <param name="Subject">Ordinary subject bound across starts.</param>
/// <param name="MessageId">Fresh command and correlation identity.</param>
/// <param name="Domain">Destination domain.</param>
/// <param name="AggregateId">Destination stream.</param>
/// <param name="Command">Concrete owner payload.</param>
/// <param name="ExpectedAddress">Whether the address permits reading the payload.</param>
/// <param name="ExpectedDispatch">Whether the public shape permits dispatch.</param>
public sealed record RegistryUiCallerCase(string Subject, string MessageId, string Domain, string AggregateId,
    Polymorphic Command, bool ExpectedAddress, bool ExpectedDispatch)
{
    /// <summary>Creates an ordinary envelope without any trusted origin or delegation.</summary>
    public CommandEnvelope Envelope() => new(MessageId, RegistryUiCallerCases.Tenant, Domain, AggregateId,
        Command.GetType().Name, JsonSerializer.SerializeToUtf8Bytes(Command, Command.GetType()), MessageId, null, Subject, null);

    /// <inheritdoc/>
    public override string ToString() => Command.GetType().Name;
}
