using Hexalith.Works.Contracts.Ports;
using Hexalith.Works.Contracts.ValueObjects;

using Shouldly;

namespace Hexalith.Works.UnitTests;

public sealed class WorkItemObligationPolicyTests
{
    [Fact]
    public void PolicyExposesExpectedTrimmedBounds()
    {
        WorkItemObligationPolicy.MinTrimmedLength.ShouldBe(1);
        WorkItemObligationPolicy.MaxTrimmedLength.ShouldBe(4_000);
    }

    [Theory]
    [MemberData(nameof(ValidObligations))]
    public void ValidObligationsAreAdmittedUsingTrimmedLength(string obligation)
    {
        WorkItemObligationPolicy.IsValid(obligation).ShouldBeTrue();
        WorkItemObligationPolicy.IsBlank(obligation).ShouldBeFalse();
        WorkItemObligationPolicy.ExceedsMaxLength(obligation).ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(BlankObligations))]
    public void BlankObligationsAreClassifiedAsBlankNotOverLimit(string? obligation)
    {
        WorkItemObligationPolicy.IsBlank(obligation).ShouldBeTrue();
        WorkItemObligationPolicy.IsValid(obligation).ShouldBeFalse();
        WorkItemObligationPolicy.ExceedsMaxLength(obligation).ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(OverLimitObligations))]
    public void OverLimitObligationsAreRejectedUsingTrimmedUtf16Length(string obligation)
    {
        WorkItemObligationPolicy.ExceedsMaxLength(obligation).ShouldBeTrue();
        WorkItemObligationPolicy.IsValid(obligation).ShouldBeFalse();
        WorkItemObligationPolicy.IsBlank(obligation).ShouldBeFalse();
    }

    [Theory]
    [InlineData("a")]
    [InlineData("  a  ")]
    [InlineData("  a")]
    [InlineData("a  ")]
    [InlineData("\t\r\nKeep surrounding whitespace\r\n\t")]
    public void ObligationValueObjectPreservesDescriptionVerbatim(string description)
    {
        var obligation = new Obligation(description);

        obligation.Description.ShouldBe(description);
    }

    [Fact]
    public void ObligationValueObjectDoesNotEnforceMaxLengthForHistoricalReplay()
    {
        string oversized = "  " + new string('x', WorkItemObligationPolicy.MaxTrimmedLength + 1) + "  ";

        var obligation = new Obligation(oversized);

        obligation.Description.ShouldBe(oversized);
        WorkItemObligationPolicy.ExceedsMaxLength(obligation.Description).ShouldBeTrue();
    }

    [Fact]
    public void ObligationValueObjectTreatsDifferentSurroundingWhitespaceAsDistinctValues()
    {
        var padded = new Obligation("  a  ");
        var unpadded = new Obligation("a");

        padded.ShouldNotBe(unpadded);
        padded.Description.ShouldBe("  a  ");
        unpadded.Description.ShouldBe("a");
    }

    [Fact]
    public void ObligationValueObjectPreservesNonNullExpectationReferenceWithPaddedAndOversizedDescriptions()
    {
        var reference = new ExpectationReference("expectation-ref-001");
        string padded = "  Keep padded description  ";
        string oversized = "\u00A0" + new string('x', WorkItemObligationPolicy.MaxTrimmedLength + 1) + "\u3000";

        var paddedObligation = new Obligation(padded, reference);
        paddedObligation.Description.ShouldBe(padded);
        paddedObligation.Reference.ShouldBe(reference);

        var oversizedObligation = new Obligation(oversized, reference);
        oversizedObligation.Description.ShouldBe(oversized);
        oversizedObligation.Reference.ShouldBe(reference);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    [InlineData("\u00A0\u3000")]
    public void ObligationValueObjectStillRejectsBlankDescriptions(string? description)
        => Should.Throw<ArgumentException>(() => new Obligation(description!));

    public static TheoryData<string> ValidObligations()
        => new()
        {
            "a",
            "  a  ",
            "\t\r\na\r\n\t",
            "\u00A0a\u3000",
            new string('a', WorkItemObligationPolicy.MaxTrimmedLength),
            "  " + new string('a', WorkItemObligationPolicy.MaxTrimmedLength),
            new string('a', WorkItemObligationPolicy.MaxTrimmedLength) + "  ",
            "  " + new string('b', WorkItemObligationPolicy.MaxTrimmedLength) + "  ",
            "\t\r\n" + new string('c', WorkItemObligationPolicy.MaxTrimmedLength) + "\r\n\t",
            "\u00A0\u3000" + new string('d', WorkItemObligationPolicy.MaxTrimmedLength) + "\u3000\u00A0",
            "a" + new string(' ', WorkItemObligationPolicy.MaxTrimmedLength - 2) + "b",
            string.Concat(Enumerable.Repeat("\U0001F600", 2_000)), // 2,000 surrogate pairs = 4,000 UTF-16 code units
            "  " + string.Concat(Enumerable.Repeat("\U0001F600", 2_000)) + "  ",
        };

    public static IEnumerable<object?[]> BlankObligations()
    {
        yield return [null];
        yield return [string.Empty];
        yield return [" "];
        yield return ["   "];
        yield return ["\t\r\n"];
        yield return ["\u00A0"];
        yield return ["\u3000"];
        yield return ["\u00A0\u3000\t\r\n"];
        yield return [new string(' ', WorkItemObligationPolicy.MaxTrimmedLength + 1)];
    }

    public static TheoryData<string> OverLimitObligations()
        => new()
        {
            new string('a', WorkItemObligationPolicy.MaxTrimmedLength + 1),
            "  " + new string('a', WorkItemObligationPolicy.MaxTrimmedLength + 1),
            new string('a', WorkItemObligationPolicy.MaxTrimmedLength + 1) + "  ",
            "  " + new string('b', WorkItemObligationPolicy.MaxTrimmedLength + 1) + "  ",
            "\t\r\n" + new string('c', WorkItemObligationPolicy.MaxTrimmedLength + 1) + "\r\n\t",
            "\u00A0\u3000" + new string('d', WorkItemObligationPolicy.MaxTrimmedLength + 1) + "\u3000\u00A0",
            "a" + new string(' ', WorkItemObligationPolicy.MaxTrimmedLength - 1) + "b",
            string.Concat(Enumerable.Repeat("\U0001F600", 2_000)) + "x", // 4,001 UTF-16 code units
            string.Concat(Enumerable.Repeat("\U0001F600", 2_001)), // 4,002 UTF-16 code units
        };
}
