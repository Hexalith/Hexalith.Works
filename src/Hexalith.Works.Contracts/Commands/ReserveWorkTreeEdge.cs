using Hexalith.PolymorphicSerializations;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Contracts.Commands;

/// <summary>Trusted evidence of one committed parent admission.</summary>
/// <param name="Admission">Committed request and unit decision.</param>
/// <param name="ParentAdmissionSequence">Source parent envelope position.</param>
[PolymorphicSerialization]
public sealed partial record ReserveWorkTreeEdge(
    ChildAdmission Admission,
    long ParentAdmissionSequence);
