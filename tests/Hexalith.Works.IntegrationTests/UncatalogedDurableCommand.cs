using Hexalith.PolymorphicSerializations;

namespace Hexalith.Works.IntegrationTests;

/// <summary>A decorated command declaration with deliberately missing compatibility evidence.</summary>
[PolymorphicSerialization]
internal sealed partial record UncatalogedDurableCommand(string WorkItemId);
