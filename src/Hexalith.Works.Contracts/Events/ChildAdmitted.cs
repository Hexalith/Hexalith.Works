using Hexalith.EventStore.Contracts.Events;
using Hexalith.PolymorphicSerializations;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Contracts.Events;

/// <summary>Parent admission, including the original unit decision.</summary>
/// <param name="AggregateId">Addressed aggregate.</param>
/// <param name="Sequence">Local domain ordinal.</param>
/// <param name="TenantId">Owning tenant.</param>
/// <param name="WorkItemId">Addressed parent or Registry.</param>
/// <param name="Admission">Committed request and unit decision.</param>
[PolymorphicSerialization]
public sealed partial record ChildAdmitted(
    string AggregateId,
    long Sequence,
    TenantId TenantId,
    WorkItemId WorkItemId,
    ChildAdmission Admission) : IEventPayload;
