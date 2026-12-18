using System.Text.Json.Serialization;

namespace Hexalith.Works.Contracts.ValueObjects;

/// <summary>Verbatim caller input. Parent and child belong to the same tenant by construction.</summary>
/// <param name="TenantId">Owning tenant.</param>
/// <param name="Parent">Parent admitting this request.</param>
/// <param name="Child">Caller-assigned child identifier.</param>
/// <param name="Obligation">Untrimmed description and optional expectation reference.</param>
/// <param name="Estimated">Optional initial estimate.</param>
/// <param name="Unit">Optional explicit unit, independent of the estimate.</param>
/// <param name="Schedule">Optional priority and due date.</param>
/// <param name="ExecutorBinding">Initial binding, without any delegated authority.</param>
/// <param name="ConversationCorrelationId">Optional conversation reference.</param>
/// <param name="SuspendParentUntilChildCompletes">Whether to install a wait after attachment.</param>
public sealed record ChildRequest(
    TenantId TenantId,
    WorkItemId Parent,
    WorkItemId Child,
    Obligation Obligation,
    decimal? Estimated = null,
    Unit? Unit = null,
    WorkItemSchedule? Schedule = null,
    ExecutorBinding? ExecutorBinding = null,
    ConversationCorrelationId? ConversationCorrelationId = null,
    [property: JsonRequired] bool SuspendParentUntilChildCompletes = false)
{
    /// <summary>Checks caller input before admission or replay of new evidence.</summary>
    public bool IsValid() => TenantId is not null && TenantId.Value is not ("tenants" or "unidentified")
        && Parent is not null && Child is not null && Parent != Child
        && Obligation is not null && WorkItemObligationPolicy.IsValid(Obligation.Description)
        && Estimated is not < 0
        && (Schedule?.Priority is not { } priority || (priority != Priority.Unknown && Enum.IsDefined(priority)));
}
