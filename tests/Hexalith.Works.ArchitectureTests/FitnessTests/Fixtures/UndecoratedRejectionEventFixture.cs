using Hexalith.EventStore.Contracts.Events;

namespace Hexalith.Works.ArchitectureTests.FitnessTests.Fixtures;

/// <summary>An undecorated concrete rejection payload fixture for boundary-predicate verification.</summary>
/// <param name="Id">The fixture identifier.</param>
internal sealed record UndecoratedRejectionEventFixture(string Id) : IRejectionEvent;
