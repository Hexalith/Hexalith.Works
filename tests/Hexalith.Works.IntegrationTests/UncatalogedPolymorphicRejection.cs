using Hexalith.EventStore.Contracts.Events;
using Hexalith.PolymorphicSerializations;

namespace Hexalith.Works.IntegrationTests;

/// <summary>A decorated polymorphic rejection fixture that must classify only as a rejection.</summary>
/// <param name="WorkItemId">The work item identifier.</param>
[PolymorphicSerialization]
internal sealed record UncatalogedPolymorphicRejection(string WorkItemId) : Polymorphic, IRejectionEvent;
