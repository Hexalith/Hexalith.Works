using System.Diagnostics.CodeAnalysis;

namespace Hexalith.Works.Contracts.ValueObjects;

/// <summary>
/// Shared admission policy for work-item obligations on creation and child-spawn commands.
/// Surrounding whitespace is ignored only for emptiness and length checks; accepted obligations
/// are stored verbatim without trimming when their trimmed length is within
/// <see cref="MinTrimmedLength"/> to <see cref="MaxTrimmedLength"/> UTF-16 code units.
/// </summary>
public static class WorkItemObligationPolicy
{
    /// <summary>Minimum permitted trimmed length in UTF-16 code units for an admitted obligation.</summary>
    public const int MinTrimmedLength = 1;

    /// <summary>Maximum permitted trimmed length in UTF-16 code units for an admitted obligation.</summary>
    public const int MaxTrimmedLength = 4_000;

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="obligation"/> is <see langword="null"/>,
    /// empty, or contains only whitespace characters.
    /// </summary>
    /// <param name="obligation">The submitted obligation text.</param>
    /// <returns><see langword="true"/> when the trimmed length is less than <see cref="MinTrimmedLength"/>; otherwise <see langword="false"/>.</returns>
    public static bool IsBlank([NotNullWhen(false)] string? obligation)
        => obligation is null || obligation.AsSpan().Trim().Length < MinTrimmedLength;

    /// <summary>
    /// Returns <see langword="true"/> when the trimmed length of <paramref name="obligation"/> exceeds
    /// <see cref="MaxTrimmedLength"/> UTF-16 code units.
    /// </summary>
    /// <param name="obligation">The submitted obligation text.</param>
    /// <returns><see langword="true"/> when the trimmed length exceeds <see cref="MaxTrimmedLength"/>; otherwise <see langword="false"/>.</returns>
    public static bool ExceedsMaxLength([NotNullWhen(true)] string? obligation)
        => obligation is not null && obligation.AsSpan().Trim().Length > MaxTrimmedLength;

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="obligation"/> is non-blank and its trimmed length
    /// is between <see cref="MinTrimmedLength"/> and <see cref="MaxTrimmedLength"/> UTF-16 code units inclusive.
    /// </summary>
    /// <param name="obligation">The submitted obligation text.</param>
    /// <returns><see langword="true"/> when <paramref name="obligation"/> is admitted; otherwise <see langword="false"/>.</returns>
    public static bool IsValid([NotNullWhen(true)] string? obligation)
        => obligation is not null
            && obligation.AsSpan().Trim().Length is >= MinTrimmedLength and <= MaxTrimmedLength;
}
