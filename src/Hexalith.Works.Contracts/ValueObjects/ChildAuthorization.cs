using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;

namespace Hexalith.Works.Contracts.ValueObjects;

/// <summary>Registry authorization copied unchanged onto the child and parent facts.</summary>
/// <param name="Admission">Validated parent evidence.</param>
/// <param name="ReservationId">Unique stable reservation identifier.</param>
/// <param name="FencingToken">Strictly increasing tenant fence.</param>
public sealed record ChildAuthorization(ChildAdmission Admission, string ReservationId, long FencingToken)
{
    /// <summary>Validates every creation field before the upstream fence compares the tuple.</summary>
    public bool Matches(CreateWorkItem command) => IsValid() && command is not null && command.Authorization == this
        && command.Parent == new ParentWorkItemReference(Admission.Request.TenantId, Admission.Request.Parent)
        && command.TenantId == Admission.Request.TenantId && command.WorkItemId == Admission.Request.Child
        && command.Obligation == Admission.Request.Obligation.Description && command.InitialEffort == Admission.InitialEffort()
        && command.ProposedParentAncestors is null && command.ProposedParentDepth == 1 && command.MaxDepth == 32
        && command.Schedule == Admission.Request.Schedule && command.ExecutorBinding == Admission.Request.ExecutorBinding
        && command.ConversationCorrelationId == Admission.Request.ConversationCorrelationId && command.Expiry is null;

    /// <summary>Only a matching committed creation can drive attachment.</summary>
    public bool Matches(WorkItemCreated fact) => IsValid() && fact is not null && fact.Authorization == this
        && fact.Parent == new ParentWorkItemReference(Admission.Request.TenantId, Admission.Request.Parent)
        && fact.TenantId == Admission.Request.TenantId && fact.WorkItemId == Admission.Request.Child
        && fact.AggregateId == fact.WorkItemId.Value && fact.Sequence > 0
        && fact.Obligation == Admission.Request.Obligation && fact.InitialEffort == Admission.InitialEffort()
        && fact.Schedule == Admission.Request.Schedule && fact.ExecutorBinding == Admission.Request.ExecutorBinding
        && fact.ConversationCorrelationId == Admission.Request.ConversationCorrelationId && fact.Expiry is null;

    /// <summary>Validates parent bookkeeping independently of the current effort.</summary>
    public bool Matches(ChildSpawned fact) => IsValid() && fact is not null && fact.Authorization == this
        && fact.TenantId == Admission.Request.TenantId && fact.WorkItemId == Admission.Request.Parent
        && fact.AggregateId == fact.WorkItemId.Value && fact.Sequence > 0 && fact.ChildWorkItemId == Admission.Request.Child
        && fact.Obligation == Admission.Request.Obligation && fact.InitialEffort == Admission.InitialEffort()
        && fact.Schedule == Admission.Request.Schedule && fact.ExecutorBinding == Admission.Request.ExecutorBinding
        && fact.ConversationCorrelationId == Admission.Request.ConversationCorrelationId
        && fact.SuspendParentUntilChildCompletes == Admission.Request.SuspendParentUntilChildCompletes;

    /// <summary>Checks the shape and integrity of the creation evidence.</summary>
    public bool IsValid() => Admission is not null && Admission.IsValid()
        && !string.IsNullOrWhiteSpace(ReservationId) && FencingToken > 0;
}
