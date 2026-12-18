using Hexalith.PolymorphicSerializations;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Contracts.Commands;

/// <summary>Trusted request for a serialized admission by the named parent.</summary>
/// <param name="RequestId">Caller key scoped by parent.</param>
/// <param name="Request">Verbatim child input.</param>
[PolymorphicSerialization]
public sealed partial record AdmitChild(
    string RequestId,
    ChildRequest Request);
