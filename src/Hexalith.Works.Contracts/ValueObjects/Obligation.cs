using Hexalith.Works.Contracts.Ports;

namespace Hexalith.Works.Contracts.ValueObjects;

/// <summary>
/// Represents the verbatim Raw Act obligation carried by a work item. Replay trusts persisted events
/// without enforcing command-admission length bounds so historical oversized obligations remain replayable.
/// </summary>
/// <remarks>Record equality includes the verbatim description. Differences in leading or trailing whitespace make descriptions unequal.</remarks>
public sealed record Obligation
{
    /// <summary>Initializes an <see cref="Obligation"/> preserving <paramref name="description"/> verbatim.</summary>
    /// <param name="description">The non-blank obligation text, stored verbatim without trimming.</param>
    /// <param name="reference">An optional reference-only pointer to an expectation.</param>
    public Obligation(string description, ExpectationReference? reference = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        Description = description;
        Reference = reference;
    }

    /// <summary>Gets the verbatim obligation description.</summary>
    public string Description { get; }

    /// <summary>
    /// Optional, reference-only pointer to an expectation that is interpreted on demand by
    /// <see cref="IExpectationResolver"/>. This is never the interpreted value: the created event and
    /// replayed state carry only this reference, so replay is deterministic whether the reference is
    /// absent or present-but-uninterpreted. The field is additive and nullable, so an obligation
    /// serialized before this field existed deserializes with a null reference.
    /// </summary>
    public ExpectationReference? Reference { get; }
}
