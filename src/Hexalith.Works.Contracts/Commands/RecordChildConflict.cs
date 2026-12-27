using Hexalith.PolymorphicSerializations;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Contracts.Commands;

/// <summary>Records a Registry request conflict without carrying either caller payload.</summary>
/// <param name="TenantId">Owning tenant.</param>
/// <param name="WorkItemId">Parent of the original request.</param>
/// <param name="RequestId">Stable request key within the parent.</param>
/// <param name="OriginalDigest">Original caller input digest before Unit resolution.</param>
/// <param name="ConflictingDigest">Digest of the distinct, refused caller input.</param>
[PolymorphicSerialization]
public sealed partial record RecordChildConflict(
    TenantId TenantId,
    WorkItemId WorkItemId,
    string RequestId,
    string OriginalDigest,
    string ConflictingDigest);
