using Hexalith.PolymorphicSerializations;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Contracts.Commands;

/// <summary>Trusted evidence of one committed reservation.</summary>
/// <param name="Admission">Committed request and unit decision.</param>
/// <param name="ReservationSequence">Source Registry envelope position.</param>
[PolymorphicSerialization]
public sealed partial record AuthorizeChildCreation(
    ChildAdmission Admission,
    long ReservationSequence);
