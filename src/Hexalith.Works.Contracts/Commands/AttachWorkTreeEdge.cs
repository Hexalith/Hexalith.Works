using Hexalith.PolymorphicSerializations;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Contracts.Commands;

/// <summary>Trusted proof of committed child creation.</summary>
/// <param name="Authorization">Current creation fence.</param>
/// <param name="ChildCreationSequence">Source child envelope position.</param>
[PolymorphicSerialization]
public sealed partial record AttachWorkTreeEdge(
    ChildAuthorization Authorization,
    long ChildCreationSequence);
