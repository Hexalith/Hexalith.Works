using Hexalith.EventStore.Contracts.Events;
using Hexalith.PolymorphicSerializations;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Contracts.Events;

/// <summary>Records a Registry request conflict without carrying either caller payload.</summary>
/// <param name="AggregateId">Parent stream.</param>
/// <param name="Sequence">Parent domain ordinal.</param>
/// <param name="TenantId">Owning tenant.</param>
/// <param name="WorkItemId">Parent of the original request.</param>
/// <param name="RequestId">Stable request key within the parent.</param>
/// <param name="OriginalDigest">Original caller input digest before Unit resolution.</param>
/// <param name="ConflictingDigest">Digest of the distinct, refused caller input.</param>
[PolymorphicSerialization]
public sealed partial record ChildRequestConflicted(
    string AggregateId,
    long Sequence,
    TenantId TenantId,
    WorkItemId WorkItemId,
    string RequestId,
    string OriginalDigest,
    string ConflictingDigest) : IEventPayload;
