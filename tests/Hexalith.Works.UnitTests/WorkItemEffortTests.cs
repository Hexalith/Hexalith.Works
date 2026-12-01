using Hexalith.Works.Contracts.ValueObjects;

using Shouldly;

namespace Hexalith.Works.UnitTests;

/// <summary>
/// Coverage for the effort model behind AC #3: estimated effort derives Remaining, the
/// Remaining=0 completion rule is only active once work is fully done, and invalid effort
/// inputs are rejected at construction rather than silently coerced.
/// </summary>
public sealed class WorkItemEffortTests
{
    [Fact]
    public void WorkItemEffort_defaults_done_to_zero_and_derives_remaining()
    {
        var effort = new WorkItemEffort(8m, new Unit("hour"));

        effort.Estimated.ShouldBe(8m);
        effort.Done.ShouldBe(0m);
        effort.Remaining.ShouldBe(8m);
    }

    [Theory]
    [InlineData(8, 0, 8)]
    [InlineData(8, 3, 5)]
    [InlineData(8, 8, 0)]
    [InlineData(4, 7, 0)]
    public void WorkItemEffort_remaining_is_estimated_minus_done(int estimated, int done, int expectedRemaining)
    {
        var effort = new WorkItemEffort(estimated, new Unit("hour"), done);

        effort.Remaining.ShouldBe(expectedRemaining);
    }

    [Fact]
    public void WorkItemEffort_rejects_negative_estimated()
        => Should.Throw<ArgumentOutOfRangeException>(() => new WorkItemEffort(-1m, new Unit("hour")));

    [Fact]
    public void WorkItemEffort_rejects_negative_done()
        => Should.Throw<ArgumentOutOfRangeException>(() => new WorkItemEffort(8m, new Unit("hour"), -1m));

    [Fact]
    public void Report_accepts_maximum_delta_with_existing_progress()
    {
        var effort = new WorkItemEffort(10m, new Unit("hour"), 7m);
        effort.Report(decimal.MaxValue).Done.ShouldBe(10m);
        effort.ReEstimate(4m).Report(decimal.MaxValue).Done.ShouldBe(7m);
        effort.ReEstimate(4m).ReEstimate(10m).Remaining.ShouldBe(3m);
    }

    [Fact]
    public void ReportBelowRemainingAddsExactlyWithMaximumEstimate()
    {
        var effort = new WorkItemEffort(decimal.MaxValue, new Unit("hour"), 7m);

        WorkItemEffort reported = effort.Report(decimal.MaxValue - 8m);

        reported.Estimated.ShouldBe(decimal.MaxValue);
        reported.Done.ShouldBe(decimal.MaxValue - 1m);
        reported.Remaining.ShouldBe(1m);
        reported.Unit.ShouldBe(effort.Unit);
    }

    [Fact]
    public void ReportSaturatesAtMaximumEstimateWhenDeltaExceedsRemaining()
    {
        var effort = new WorkItemEffort(decimal.MaxValue, new Unit("hour"), 7m);

        WorkItemEffort reported = effort.Report(decimal.MaxValue);

        reported.Done.ShouldBe(decimal.MaxValue);
        reported.Remaining.ShouldBe(0m);
    }

    [Fact]
    public void ReportSmallDeltaPreservesExistingOverrun()
    {
        var effort = new WorkItemEffort(4m, new Unit("hour"), 7m);

        effort.Report(1m).ShouldBe(effort);
    }

    [Fact]
    public void ReportAtZeroRemainingPreservesDoneAtMaximumValue()
    {
        var overrun = new WorkItemEffort(4m, new Unit("hour"), decimal.MaxValue);
        var exactlyDone = new WorkItemEffort(decimal.MaxValue, overrun.Unit, decimal.MaxValue);

        overrun.Remaining.ShouldBe(0m);
        overrun.Report(1m).ShouldBe(overrun);
        exactlyDone.Remaining.ShouldBe(0m);
        exactlyDone.Report(decimal.MaxValue).ShouldBe(exactlyDone);
    }

    [Fact]
    public void WorkItemEffort_rejects_null_unit()
        => Should.Throw<ArgumentNullException>(() => new WorkItemEffort(8m, null!));

    [Fact]
    public void WorkItemEffort_report_accumulates_done_and_re_derives_remaining()
    {
        // AC #1/#2: Report returns a new effort with Done advanced by the delta and Remaining re-derived;
        // chaining reports accumulates without ever storing Remaining.
        WorkItemEffort first = new WorkItemEffort(8m, new Unit("hour")).Report(3m);
        first.Done.ShouldBe(3m);
        first.Remaining.ShouldBe(5m);

        WorkItemEffort second = first.Report(2m);
        second.Done.ShouldBe(5m);
        second.Remaining.ShouldBe(3m);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public void WorkItemEffort_report_rejects_non_positive_delta(int delta)
        => Should.Throw<ArgumentOutOfRangeException>(() => new WorkItemEffort(8m, new Unit("hour")).Report(delta));

    [Fact]
    public void WorkItemEffort_re_estimate_preserves_unit_and_done()
    {
        var effort = new WorkItemEffort(8m, new Unit("hour"), 6m);

        WorkItemEffort reEstimated = effort.ReEstimate(4m);

        reEstimated.Estimated.ShouldBe(4m);
        reEstimated.Unit.ShouldBe(effort.Unit);
        reEstimated.Done.ShouldBe(6m);
        reEstimated.Remaining.ShouldBe(0m);
    }

    [Fact]
    public void WorkItemEffort_re_estimate_rejects_negative_estimated()
        => Should.Throw<ArgumentOutOfRangeException>(() => new WorkItemEffort(8m, new Unit("hour")).ReEstimate(-1m));
}
