using Hexalith.PolymorphicSerializations;

namespace Hexalith.Works.ArchitectureTests.FitnessTests.Fixtures;

/// <summary>A concrete wire-attributed fixture for boundary-predicate verification.</summary>
/// <param name="Id">The fixture identifier.</param>
[PolymorphicSerialization]
internal sealed record WireAttributedDeclarationFixture(string Id);
