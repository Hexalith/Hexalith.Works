using Hexalith.PolymorphicSerializations;

namespace Hexalith.Works.ArchitectureTests.FitnessTests.Fixtures;

/// <summary>An undecorated concrete polymorphic command fixture for boundary and wire-shape negative controls.</summary>
/// <param name="Id">The fixture identifier.</param>
internal sealed record UndecoratedPolymorphicCommandFixture(string Id) : Polymorphic;
