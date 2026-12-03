using Hexalith.PolymorphicSerializations;

namespace Hexalith.Works.IntegrationTests;

/// <summary>A fixture contract deliberately omitted from the Works compatibility evidence.</summary>
internal sealed record UncatalogedUndecoratedCommand(string WorkItemId) : Polymorphic;
