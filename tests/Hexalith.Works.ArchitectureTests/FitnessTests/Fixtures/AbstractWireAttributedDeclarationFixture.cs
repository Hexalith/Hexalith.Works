using Hexalith.PolymorphicSerializations;

namespace Hexalith.Works.ArchitectureTests.FitnessTests.Fixtures;

/// <summary>An abstract wire-attributed fixture for boundary-predicate verification.</summary>
/// <param name="Id">The fixture identifier.</param>
[PolymorphicSerialization]
internal abstract record AbstractWireAttributedDeclarationFixture(string Id);
