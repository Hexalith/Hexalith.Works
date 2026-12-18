using Hexalith.PolymorphicSerializations;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Contracts.Events;

/// <summary>Registry intake, before any topology reservation.</summary>
/// <param name="AggregateId">Addressed aggregate.</param>
/// <param name="Sequence">Local domain ordinal.</param>
/// <param name="TenantId">Owning tenant.</param>
/// <param name="WorkItemId">Addressed parent or Registry.</param>
/// <param name="RequestId">Caller key scoped by parent.</param>
/// <param name="Request">Verbatim child input.</param>
[PolymorphicSerialization]
public sealed partial record ChildRequested(
    string AggregateId,
    long Sequence,
    TenantId TenantId,
    WorkItemId WorkItemId,
    string RequestId,
    ChildRequest Request) : IWorkTreeEvent;
