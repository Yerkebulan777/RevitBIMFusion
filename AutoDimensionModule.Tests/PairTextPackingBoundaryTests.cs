using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class PairTextPackingBoundaryTests
{
    [Fact]
    public void WallFallbackUsesAxisInsteadOfWallOutline()
    {
        var wall = new PlanWallAxes.Axis(new XYZ(0, 2, 0), XYZ.BasisX, 10, 0.5, 1);
        PairTextPacking.Segment segment = Assert.Single(PlanWallAxes.BuildPackingBoundary([wall], []));
        Assert.Equal(new LabelPoint(0, 2), segment.Start);
        Assert.Equal(new LabelPoint(10, 2), segment.End);
    }
    private static readonly LabelMetrics Metrics = new(0.1, 0.3) { GlyphLift = 0.03 };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingAndUnrelatedContoursUseFallback(bool unrelatedRoom)
    {
        var boundaries = new Dictionary<ElementId, PairTextPacking.Segment[]>();
        if (unrelatedRoom)
        {
            boundaries[new ElementId(2)] = [Wall(10)];
        }

        var result = new PairTextPacking().EvaluateAvailableSpace(Line(1), Metrics, boundaries, () => [Wall(0.5)], [], [3]);

        Assert.True(GapMm(result) <= 250);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RegisteredContourSuppressesFallbackEvenWhenEmptyOrAnotherRoomIsMissing(bool empty)
    {
        var boundaries = new Dictionary<ElementId, PairTextPacking.Segment[]>
        {
            [new ElementId(1)] = empty ? [] : [Wall(10)],
        };

        var result = new PairTextPacking().EvaluateAvailableSpace(Line(1, 2), Metrics, boundaries, () => [Wall(0.5)], [], [3]);

        Assert.True(GapMm(result) >= 750);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void EveryRoomContourCanLimitTheSameText(int blockingRoom)
    {
        PairTextPacking.Segment blocker = Wall(0.5);
        var boundaries = new Dictionary<ElementId, PairTextPacking.Segment[]>
        {
            [new ElementId(1)] = [blockingRoom == 1 ? blocker : Wall(10)],
            [new ElementId(2)] = [blockingRoom == 2 ? blocker : Wall(10)],
        };

        var result = new PairTextPacking().EvaluateAvailableSpace(Line(1, 2), Metrics, boundaries, () => [], [], [3]);

        Assert.True(GapMm(result) <= 250);
        Assert.Equal(blocker, result.Space.Obstacle);
    }

    [Fact]
    public void LiveDimensionLineLimitsTextAlongWithRoomContours()
    {
        var boundaries = new Dictionary<ElementId, PairTextPacking.Segment[]>
        {
            [new ElementId(1)] = [Wall(10)],
            [new ElementId(2)] = [Wall(-1)],
        };
        var dimensionLine = Wall(200 / 304.8) with { DimLineId = 17 };

        var result = new PairTextPacking().EvaluateAvailableSpace(Line(1, 2), Metrics, boundaries, () => [], [dimensionLine], [3]);

        Assert.Equal(1, result.Rows);
        Assert.True(GapMm(result) <= 250);
        Assert.Equal(17, result.Space.Obstacle?.DimLineId);
    }

    [Fact]
    public void InnerContourSegmentsRemainObstacles()
    {
        var boundaries = new Dictionary<ElementId, PairTextPacking.Segment[]>
        {
            [new ElementId(1)] = [Wall(10), Wall(-1), new(new(4, 0.5), new(6, 0.5))],
        };

        var result = new PairTextPacking().EvaluateAvailableSpace(Line(1), Metrics, boundaries, () => [], [], [3]);

        Assert.True(GapMm(result) <= 250);
    }

    [Fact]
    public void ReusedScorerDoesNotRetainContoursOrDimensionLines()
    {
        var scorer = new PairTextPacking();
        var boundaries = new Dictionary<ElementId, PairTextPacking.Segment[]> { [new ElementId(1)] = [Wall(0.5)] };
        var blocked = scorer.EvaluateAvailableSpace(Line(1), Metrics, boundaries, () => [], [Wall(0.4)], [3]);
        var open = scorer.EvaluateAvailableSpace(Line(2), Metrics, boundaries, () => [Wall(10)], [], [3]);

        Assert.True(GapMm(blocked) <= 250);
        Assert.True(GapMm(open) >= 750);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void TooFewReferencesHaveNoPackingBonuses(int count)
    {
        DimLine line = Line() with { ReferenceAlongFt = Enumerable.Repeat(0d, count).ToArray() };
        var result = new PairTextPacking().EvaluateAvailableSpace(line, Metrics, new Dictionary<ElementId, PairTextPacking.Segment[]>(), () => [], [], []);

        Assert.Equal(default, result);
    }

    private static double GapMm(PairTextPacking.Result result) => result.Space.GapFt * 304.8;

    private static DimLine Line(params long[] rooms)
        => new(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            Rooms = [.. rooms.Select(id => new RoomRef(new ElementId(id), 100, XYZ.Zero))],
            ReferenceAlongFt = [0, 10],
        };

    private static PairTextPacking.Segment Wall(double y) => new(new(-10, y), new(30, y));
}