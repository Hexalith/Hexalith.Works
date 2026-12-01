using System.Diagnostics.CodeAnalysis;

namespace Hexalith.Works.Contracts.ValueObjects;

/// <summary>
/// Shared admission policy for optional free-text act notes on work-item commands.
/// Notes are admitted verbatim when absent (<see langword="null"/>) or within <see cref="MaxLength"/> UTF-16 characters;
/// surrounding whitespace is neither trimmed nor stripped.
/// </summary>
public static class WorkItemActNotePolicy
{
    /// <summary>Maximum permitted length in UTF-16 characters for an admitted act note.</summary>
    public const int MaxLength = 1_000;

    /// <summary>Stable bounded rejection reason when an act note exceeds <see cref="MaxLength"/>; never echoes note content.</summary>
    public const string TooLongReason = "Act note must not exceed 1000 characters.";

    /// <summary>Returns <see langword="true"/> when <paramref name="note"/> is <see langword="null"/> or has length at most <see cref="MaxLength"/>.</summary>
    /// <param name="note">The submitted optional note, evaluated verbatim without trimming.</param>
    /// <returns><see langword="true"/> when <paramref name="note"/> is admitted; otherwise <see langword="false"/>.</returns>
    public static bool IsValid(string? note)
        => note is null || note.Length <= MaxLength;

    /// <summary>Validates <paramref name="note"/> verbatim without trimming and outputs <see cref="TooLongReason"/> on refusal.</summary>
    /// <param name="note">The submitted optional note, evaluated verbatim without trimming.</param>
    /// <param name="rejectionReason">Receives <see cref="TooLongReason"/> when invalid; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when admitted; otherwise <see langword="false"/>.</returns>
    public static bool TryValidate(string? note, [NotNullWhen(false)] out string? rejectionReason)
    {
        if (IsValid(note))
        {
            rejectionReason = null;
            return true;
        }

        rejectionReason = TooLongReason;
        return false;
    }
}
