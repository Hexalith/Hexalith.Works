using Hexalith.PolymorphicSerializations;

namespace Hexalith.Works.ArchitectureTests.FitnessTests.Fixtures;

/// <summary>An abstract undecorated polymorphic base fixture for boundary-predicate verification.</summary>
/// <param name="Id">The fixture identifier.</param>
internal abstract record AbstractPolymorphicFixture(string Id) : Polymorphic;
