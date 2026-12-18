using Hexalith.EventStore.Contracts.Events;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Contracts.Events;

/// <summary>Facts belonging exclusively to the tenant work-tree Registry stream.</summary>
public interface IWorkTreeEvent : IEventPayload
{
    /// <summary>Gets the fixed Registry address.</summary>
    string AggregateId { get; }

    /// <summary>Gets the local domain ordinal.</summary>
    long Sequence { get; }

    /// <summary>Gets the owning tenant.</summary>
    TenantId TenantId { get; }

    /// <summary>Gets the addressed Registry identity for the common Works event reader.</summary>
    WorkItemId WorkItemId { get; }
}
