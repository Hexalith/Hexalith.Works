using Hexalith.PolymorphicSerializations;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Contracts.Events;

/// <summary>Exclusive child reservation following admissibility checks.</summary>
/// <param name="AggregateId">Addressed aggregate.</param>
/// <param name="Sequence">Local domain ordinal.</param>
/// <param name="TenantId">Owning tenant.</param>
/// <param name="WorkItemId">Addressed parent or Registry.</param>
/// <param name="Admission">Committed request and unit decision.</param>
/// <param name="ParentAdmissionSequence">Source parent envelope position.</param>
[PolymorphicSerialization]
public sealed partial record EdgeReserved(
    string AggregateId,
    long Sequence,
    TenantId TenantId,
    WorkItemId WorkItemId,
    ChildAdmission Admission,
    long ParentAdmissionSequence) : IWorkTreeEvent;
