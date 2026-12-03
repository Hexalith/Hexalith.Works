using Hexalith.EventStore.Contracts.Events;

namespace Hexalith.Works.ArchitectureTests.FitnessTests.Fixtures;

/// <summary>An undecorated concrete event payload fixture for boundary and wire-shape negative controls.</summary>
/// <param name="AggregateId">The aggregate identifier.</param>
/// <param name="Sequence">The stream sequence number.</param>
internal sealed record UndecoratedEventPayloadFixture(string AggregateId, long Sequence) : IEventPayload;
