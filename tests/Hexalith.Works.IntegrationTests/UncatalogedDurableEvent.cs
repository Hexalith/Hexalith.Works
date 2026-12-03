using Hexalith.EventStore.Contracts.Events;

namespace Hexalith.Works.IntegrationTests;

/// <summary>An undecorated fixture that must be discovered by its event marker alone.</summary>
internal sealed record UncatalogedDurableEvent(string WorkItemId) : IEventPayload;
