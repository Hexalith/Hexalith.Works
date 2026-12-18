using Hexalith.PolymorphicSerializations;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Contracts.Commands;

/// <summary>Public request addressed exclusively to the tenant Registry.</summary>
/// <param name="RequestId">Caller key scoped by parent.</param>
/// <param name="Request">Verbatim child input.</param>
[PolymorphicSerialization]
public sealed partial record RequestChild(
    string RequestId,
    ChildRequest Request);
