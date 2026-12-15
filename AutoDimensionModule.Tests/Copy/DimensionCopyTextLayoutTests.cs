using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionCopyTextLayoutTests
{
    private static readonly DimensionCopyTolerances Tolerances = DimensionCopyTolerances.Default;
    private static readonly CopyLinePlan Line = new(XYZ.Zero, new XYZ(1, 0, 0), Feet(2200));

    [Fact]
    public void ShuffledSourceAndTargetSegmentsTransferOffsetsFromTheirOwnWitnessMidpoints()
    {
        var source = new DimensionCopyTextLayout.Snapshot(Line, Distances(2200, 0, 1200, 1100), false);
        DimensionCopyTextLayout.SourceText[] texts =
        [
            new(Point(1400, 100), Point(1450, 200)) { Prefix = "middle" },
            new(Point(570, 80), Point(560, 120)) { Prefix = "first" },
            new(Point(1900, 130), Point(1950, 160)) { Prefix = "last" },
        ];
        CopyTextLayout? layout = DimensionCopyTextLayout.CaptureSource(
            source, () => Distances(1050, 550, 1650), index => texts[index],
            () => throw new InvalidOperationException("A chain has no whole-dimension leader."), Tolerances);

        Assert.NotNull(layout);
        Assert.Equal([1, 0, 2], layout.Segments.Select(static segment => segment.Interval));
        Assert.Equal(["middle", "first", "last"], layout.Segments.Select(static segment => segment.Prefix));
        Assert.Null(layout.HasLeader);
        AssertPoint(Point(250, 100), layout.Segments[0].TextOffset);
        AssertPoint(Point(0, 80), layout.Segments[1].TextOffset);

        var target = new DimensionCopyTextLayout.Snapshot(Line, Distances(2100, 1000, 0, 1100), false);
        DimensionCopyTextLayout.TargetPlan plan = DimensionCopyTextLayout.PlanTarget(
            target, layout, () => Distances(1600, 500, 1050), Tolerances);

        Assert.True(plan.CanApply);
        Assert.Equal([2, 1, 0], plan.Placements.Select(static placement => placement!.TargetIndex));
        Assert.Equal([false, true, false], plan.Placements.Select(static placement => placement!.KeepDefaultPosition));
        AssertPoint(Point(1050, 0), plan.Placements[0]!.Mid);
        AssertPoint(Point(1300, 100), plan.Placements[0]!.Mid + layout.Segments[0].TextOffset!);
        AssertPoint(Point(1350, 200), plan.Placements[0]!.Mid + layout.Segments[0].LeaderOffset!);
        AssertPoint(Point(500, 0), plan.Placements[1]!.Mid);
        AssertPoint(Point(1600, 0), plan.Placements[2]!.Mid);
    }

    [Theory]
    [InlineData(29, 0, true)]
    [InlineData(30, 0, true)]
    [InlineData(31, 31, true)]
    [InlineData(150, 150, true)]
    [InlineData(151, 151, false)]
    [InlineData(-150, -150, true)]
    [InlineData(-151, -151, false)]
    public void WholeDimensionUsesThirtyMillimetresForNormalizationAndOneHundredFiftyForDefaultPosition(double sourceShift, double normalizedShift, bool keepDefault)
    {
        var source = new DimensionCopyTextLayout.Snapshot(Line, Distances(500, -500), true);
        CopyTextLayout? layout = DimensionCopyTextLayout.CaptureSource(
            source, UnusedOrigins,
            _ => new DimensionCopyTextLayout.SourceText(Point(sourceShift, 90), Point(250, 130)),
            static () => false, Tolerances);

        Assert.NotNull(layout);
        AssertPoint(Point(normalizedShift, 90), layout.Segments[0].TextOffset);
        var target = new DimensionCopyTextLayout.Snapshot(Line, Distances(1100, 100), true);
        DimensionCopyTextLayout.TargetPlan plan = DimensionCopyTextLayout.PlanTarget(target, layout, UnusedOrigins, Tolerances);

        Assert.True(plan.CanApply);
        DimensionCopyTextLayout.Placement placement = Assert.IsType<DimensionCopyTextLayout.Placement>(Assert.Single(plan.Placements));
        Assert.Equal(0, placement.TargetIndex);
        AssertPoint(Point(600, 0), placement.Mid);
        Assert.Equal(keepDefault, placement.KeepDefaultPosition);
        Assert.Equal<bool?>(keepDefault ? null : false, plan.HasLeader);
    }

    [Fact]
    public void ReversedVerticalLineKeepsGlobalXyOffsetsAndDropsSourceZ()
    {
        var line = new CopyLinePlan(Point(200, 1200), new XYZ(0, -1, 0), Feet(1000));
        var snapshot = new DimensionCopyTextLayout.Snapshot(line, Distances(0, 1000), true);
        CopyTextLayout? layout = DimensionCopyTextLayout.CaptureSource(
            snapshot, UnusedOrigins,
            _ => new DimensionCopyTextLayout.SourceText(new XYZ(Feet(290), Feet(549), 12), null),
            static () => true, Tolerances);

        Assert.NotNull(layout);
        AssertPoint(Point(90, -151), layout.Segments[0].TextOffset);
        DimensionCopyTextLayout.TargetPlan plan = DimensionCopyTextLayout.PlanTarget(snapshot, layout, UnusedOrigins, Tolerances);
        Assert.True(plan.CanApply);
        Assert.False(plan.Placements[0]!.KeepDefaultPosition);
        Assert.True(plan.HasLeader);
    }

    [Fact]
    public void UnreadablePointsPreserveLabelsAndDoNotBecomeDefaultPositions()
    {
        var snapshot = new DimensionCopyTextLayout.Snapshot(Line, Distances(0, 1000), true);
        CopyTextLayout? layout = DimensionCopyTextLayout.CaptureSource(
            snapshot, UnusedOrigins,
            _ => new DimensionCopyTextLayout.SourceText(null, null)
            {
                Prefix = "prefix", Suffix = "suffix", Above = "above", Below = "below", ValueOverride = "override",
            }, static () => true, Tolerances);

        Assert.NotNull(layout);
        CopySegmentText text = Assert.Single(layout.Segments);
        Assert.Null(text.TextOffset);
        Assert.Null(text.LeaderOffset);
        Assert.Equal(("prefix", "suffix", "above", "below", "override"), (text.Prefix, text.Suffix, text.Above, text.Below, text.ValueOverride));
        DimensionCopyTextLayout.TargetPlan plan = DimensionCopyTextLayout.PlanTarget(snapshot, layout, UnusedOrigins, Tolerances);
        Assert.True(plan.CanApply);
        Assert.False(plan.Placements[0]!.KeepDefaultPosition);
        Assert.True(plan.HasLeader);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void InvalidSourceOriginsStopBeforeReadingTextOrLeader(int problem)
    {
        var snapshot = new DimensionCopyTextLayout.Snapshot(Line, Distances(0, 1000, 1100), false);
        CopyTextLayout? layout = DimensionCopyTextLayout.CaptureSource(
            snapshot, () => InvalidOrigins(problem),
            _ => throw new InvalidOperationException("Text must not be read."),
            () => throw new InvalidOperationException("Leader must not be read."), Tolerances);

        Assert.Null(layout);
    }

    [Fact]
    public void WholeSourceWithoutTwoWitnessesStopsBeforeReadingProperties()
    {
        var snapshot = new DimensionCopyTextLayout.Snapshot(Line, Distances(0), true);
        Assert.Null(DimensionCopyTextLayout.CaptureSource(
            snapshot, UnusedOrigins,
            _ => throw new InvalidOperationException("Text must not be read."),
            () => throw new InvalidOperationException("Leader must not be read."), Tolerances));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void InvalidTargetOriginsSkipTheEntireLayout(int problem)
    {
        var snapshot = new DimensionCopyTextLayout.Snapshot(Line, Distances(0, 1000, 1100), false);
        var layout = new CopyTextLayout([Text(0), Text(1)], null);
        DimensionCopyTextLayout.TargetPlan plan = DimensionCopyTextLayout.PlanTarget(
            snapshot, layout, () => InvalidOrigins(problem), Tolerances);

        Assert.False(plan.CanApply);
        Assert.Empty(plan.Placements);
        Assert.Contains("missing or ambiguous", plan.Detail);
        Assert.Null(plan.HasLeader);
    }

    [Fact]
    public void DuplicateSourceIntervalsStopBeforeReadingTargetOrigins()
    {
        var snapshot = new DimensionCopyTextLayout.Snapshot(Line, Distances(0, 1000, 1100), false);
        var layout = new CopyTextLayout([Text(0), Text(0)], null);
        DimensionCopyTextLayout.TargetPlan plan = DimensionCopyTextLayout.PlanTarget(snapshot, layout, UnusedOrigins, Tolerances);

        Assert.False(plan.CanApply);
        Assert.Equal("source segment intervals are not unique; text skipped", plan.Detail);
    }

    [Fact]
    public void SegmentCountMismatchStopsBeforeReadingTargetOrigins()
    {
        var snapshot = new DimensionCopyTextLayout.Snapshot(Line, Distances(0, 1000, 1100), false);
        var layout = new CopyTextLayout([Text(0)], null);
        DimensionCopyTextLayout.TargetPlan plan = DimensionCopyTextLayout.PlanTarget(snapshot, layout, UnusedOrigins, Tolerances);

        Assert.False(plan.CanApply);
        Assert.EndsWith("; segments 0 != 1", plan.Detail);
    }

    [Fact]
    public void MissingSourceIntervalRemainsASegmentSkip()
    {
        var snapshot = new DimensionCopyTextLayout.Snapshot(Line, Distances(0, 1000), true);
        var layout = new CopyTextLayout([Text(9)], true);
        DimensionCopyTextLayout.TargetPlan plan = DimensionCopyTextLayout.PlanTarget(snapshot, layout, UnusedOrigins, Tolerances);

        Assert.True(plan.CanApply);
        Assert.Null(Assert.Single(plan.Placements));
        Assert.True(plan.HasLeader);
    }

    private static CopySegmentText Text(int interval) => new(interval, null, null, "", "", "", "", "");

    private static IReadOnlyList<double> InvalidOrigins(int problem) => problem switch
    {
        0 => Distances(500),
        1 => Distances(500, 500),
        _ => [Feet(500), double.NaN],
    };

    private static IReadOnlyList<double> UnusedOrigins() => throw new InvalidOperationException("Origins must not be read.");

    private static double[] Distances(params double[] millimetres) => [.. millimetres.Select(Feet)];

    private static XYZ Point(double x, double y) => new(Feet(x), Feet(y), 0);

    private static double Feet(double millimetres) => UnitManager.MmToFoot(millimetres);

    private static void AssertPoint(XYZ expected, XYZ? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected.X, actual.X, 9);
        Assert.Equal(expected.Y, actual.Y, 9);
        Assert.Equal(expected.Z, actual.Z, 9);
    }
}
