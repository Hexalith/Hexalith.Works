using Hexalith.PolymorphicSerializations;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Contracts.Events;

/// <summary>Durable refusal containing no caller text.</summary>
/// <param name="AggregateId">Addressed aggregate.</param>
/// <param name="Sequence">Local domain ordinal.</param>
/// <param name="TenantId">Owning tenant.</param>
/// <param name="WorkItemId">Addressed parent or Registry.</param>
/// <param name="Parent">Requesting parent.</param>
/// <param name="Child">Requested child.</param>
/// <param name="RequestId">Caller key scoped by parent.</param>
/// <param name="RequestDigest">Digest identifying the refused input.</param>
/// <param name="Reason">Bounded domain refusal code.</param>
[PolymorphicSerialization]
public sealed partial record EdgeRefused(
    string AggregateId,
    long Sequence,
    TenantId TenantId,
    WorkItemId WorkItemId,
    WorkItemId Parent,
    WorkItemId Child,
    string RequestId,
    string RequestDigest,
    string Reason) : IWorkTreeEvent
{
    /// <summary>Identifies the first request for a conflict. Historical refusals have no parent effect.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? OriginalDigest { get; init; }
}
