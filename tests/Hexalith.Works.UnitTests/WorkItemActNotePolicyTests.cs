using Hexalith.Works.Contracts.ValueObjects;

using Shouldly;

namespace Hexalith.Works.UnitTests;

public sealed class WorkItemActNotePolicyTests
{
    [Fact]
    public void PolicyExposesExpectedBoundAndFixedRejectionReason()
    {
        WorkItemActNotePolicy.MaxLength.ShouldBe(1_000);
        WorkItemActNotePolicy.TooLongReason.ShouldBe("Act note must not exceed 1000 characters.");
    }

    [Theory]
    [MemberData(nameof(ValidNotes))]
    public void ValidNotesAreAdmittedWithoutTrimming(string? note)
    {
        WorkItemActNotePolicy.IsValid(note).ShouldBeTrue();
        WorkItemActNotePolicy.TryValidate(note, out string? reason).ShouldBeTrue();
        reason.ShouldBeNull();
    }

    [Theory]
    [MemberData(nameof(OverLimitNotes))]
    public void OverLimitNotesAreRejectedWithoutTrimmingOrEchoing(string note, string sentinel)
    {
        WorkItemActNotePolicy.IsValid(note).ShouldBeFalse();
        WorkItemActNotePolicy.TryValidate(note, out string? reason).ShouldBeFalse();
        reason.ShouldBe(WorkItemActNotePolicy.TooLongReason);
        reason.ShouldNotContain(sentinel, Case.Insensitive);
    }

    public static IEnumerable<object?[]> ValidNotes()
    {
        yield return [null];
        yield return [string.Empty];
        yield return ["   "];
        yield return ["\r\n\t"];
        yield return [new string('a', WorkItemActNotePolicy.MaxLength)];
        yield return [new string(' ', WorkItemActNotePolicy.MaxLength)];
        yield return [" " + new string('b', WorkItemActNotePolicy.MaxLength - 2) + " "];
        yield return ["\r\n" + new string('c', WorkItemActNotePolicy.MaxLength - 3) + "\t"];
        yield return [string.Concat(Enumerable.Repeat("\U0001F600", 500))]; // 500 surrogate pairs = 1,000 UTF-16 code units
    }

    public static TheoryData<string, string> OverLimitNotes()
    {
        const string plainSentinel = "PLAIN-SECRET-NOTE";
        const string paddedSentinel = "PADDED-SECRET-NOTE";
        const string crlfTabSentinel = "CRLFTAB-SECRET-NOTE";
        return new TheoryData<string, string>
        {
            { plainSentinel + new string('a', WorkItemActNotePolicy.MaxLength + 1 - plainSentinel.Length), plainSentinel },
            { " " + paddedSentinel + new string('b', WorkItemActNotePolicy.MaxLength - 1 - paddedSentinel.Length) + " ", paddedSentinel },
            { "\r\n" + crlfTabSentinel + new string('c', WorkItemActNotePolicy.MaxLength - 2 - crlfTabSentinel.Length) + "\t", crlfTabSentinel },
            { new string(' ', WorkItemActNotePolicy.MaxLength + 1), "   " },
            { string.Concat(Enumerable.Repeat("\U0001F600", 501)), "\U0001F600" }, // 501 surrogate pairs = 1,002 UTF-16 code units
        };
    }
}
