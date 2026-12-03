using Hexalith.EventStore.Contracts.Events;

namespace Hexalith.Works.ArchitectureTests.FitnessTests.Fixtures;

/// <summary>An abstract undecorated event payload base fixture for boundary-predicate verification.</summary>
/// <param name="Id">The fixture identifier.</param>
internal abstract record AbstractEventPayloadFixture(string Id) : IEventPayload;
