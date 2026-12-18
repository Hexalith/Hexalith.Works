using Hexalith.PolymorphicSerializations;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Contracts.Events;

/// <summary>Matching committed child creation makes this edge authoritative.</summary>
/// <param name="AggregateId">Addressed aggregate.</param>
/// <param name="Sequence">Local domain ordinal.</param>
/// <param name="TenantId">Owning tenant.</param>
/// <param name="WorkItemId">Addressed parent or Registry.</param>
/// <param name="Authorization">Current creation fence.</param>
/// <param name="ChildCreationSequence">Source child envelope position.</param>
[PolymorphicSerialization]
public sealed partial record EdgeAttached(
    string AggregateId,
    long Sequence,
    TenantId TenantId,
    WorkItemId WorkItemId,
    ChildAuthorization Authorization,
    long ChildCreationSequence) : IWorkTreeEvent;
