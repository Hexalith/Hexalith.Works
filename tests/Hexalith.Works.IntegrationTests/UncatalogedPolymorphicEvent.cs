using Hexalith.EventStore.Contracts.Events;
using Hexalith.PolymorphicSerializations;

namespace Hexalith.Works.IntegrationTests;

/// <summary>A decorated polymorphic event fixture that must classify only as a success event.</summary>
[PolymorphicSerialization]
internal sealed record UncatalogedPolymorphicEvent(string WorkItemId) : Polymorphic, IEventPayload;
