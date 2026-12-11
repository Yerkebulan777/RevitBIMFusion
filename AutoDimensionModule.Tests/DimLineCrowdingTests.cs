using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimLineCrowdingTests
{
    private const long OwnHost = 1;
    private const long OtherHost = 2;

    [Fact]
    public void LoneLineHasNoCrowding()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000);

        Assert.Equal(1, DimLineCrowding.Measure(line, [line], []));
    }

    [Fact]
    public void GapIncludesOnlyRelevantParallelDimensionLines()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000);
        DimLine ahead = Line(2, along0Mm: 0, along1Mm: 4000, perpMm: 1000);
        DimLine sameDirectionDuplicate = Line(3, along0Mm: 0, along1Mm: 4000, perpMm: 290);
        DimLine opposingDirection = Line(4, along0Mm: 0, along1Mm: 4000, normal: new XYZ(0, -1, 0), perpMm: -290);
        DimLine behind = Line(5, along0Mm: 0, along1Mm: 4000, perpMm: -1000);

        Assert.Equal(DimLineScore.GapShare(1000), Rescore(line, [line, ahead]).Score!.Value.Gap, 9);
        Assert.Equal(1, Rescore(line, [line, sameDirectionDuplicate]).Score!.Value.Gap, 9);
        Assert.Equal(DimLineScore.GapShare(290), Rescore(line, [line, opposingDirection]).Score!.Value.Gap, 9);
        Assert.Equal(1, Rescore(line, [line, behind]).Score!.Value.Gap, 9);
    }

    [Fact]
    public void PerpendicularNeighbourCountsAsCrowding()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000);
        DimLine crossing = Line(2, along0Mm: -1000, along1Mm: 4000, direction: new XYZ(0, 1, 0), normal: new XYZ(-1, 0, 0), perpMm: -2000);

        Assert.Equal(0.2, DimLineCrowding.Measure(line, [line, crossing], []), 9);
    }

    [Fact]
    public void ParallelNeighbourCountsByDistance()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000);
        DimLine neighbour = Line(2, along0Mm: 0, along1Mm: 4000, perpMm: 300);

        Assert.Equal(-1, DimLineCrowding.Measure(line, [line, Line(2, along0Mm: 0, along1Mm: 4000, normal: new XYZ(0, -1, 0), perpMm: -200)], []), 9);
        Assert.Equal(-1, DimLineCrowding.Measure(line, [line, Line(2, along0Mm: 0, along1Mm: 4000, normal: new XYZ(0, -1, 0), perpMm: -250)], []), 9);
        Assert.Equal(-0.92, DimLineCrowding.Measure(line, [line, neighbour], []), 9);
        Assert.Equal(0, DimLineCrowding.Measure(line, [line, Line(2, along0Mm: 0, along1Mm: 4000, perpMm: 875)], []), 9);
        Assert.Equal(1, DimLineCrowding.Measure(line, [line, Line(2, along0Mm: 0, along1Mm: 4000, perpMm: 1500)], []), 9);
        Assert.Equal(1, DimLineCrowding.Measure(line, [line, Line(2, along0Mm: 0, along1Mm: 4000, perpMm: 2000)], []), 9);
    }

    [Fact]
    public void LinesOutsideAlongRangeAreNotCrowding()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 1000);
        DimLine corner = Line(2, along0Mm: 0, along1Mm: 2000, direction: new XYZ(0, 1, 0), normal: new XYZ(-1, 0, 0), perpMm: -1000);
        DimLine beyondEnd = Line(3, along0Mm: 0, along1Mm: 2000, direction: new XYZ(0, 1, 0), normal: new XYZ(-1, 0, 0), perpMm: -1200);
        DimLine parallelAhead = Line(4, along0Mm: 1100, along1Mm: 3000, perpMm: 300);
        DimLine inside = Line(5, along0Mm: 0, along1Mm: 2000, direction: new XYZ(0, 1, 0), normal: new XYZ(-1, 0, 0), perpMm: -800);

        Assert.Equal(1, DimLineCrowding.Measure(line, [line, corner, beyondEnd, parallelAhead], []));
        Assert.Equal(-0.768889067, DimLineCrowding.Measure(line, [line, inside], []), 9);
    }

    [Fact]
    public void SameAxisNeighbourIsNotCrowding()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000);
        DimLine overlap = Line(2, along0Mm: 1000, along1Mm: 3000, perpMm: 290);
        DimLine endToEnd = Line(3, along0Mm: 4500, along1Mm: 8000);
        DimLine offAxis = Line(4, along0Mm: 1000, along1Mm: 3000, perpMm: 300);
        DimLine opposingDirection = Line(5, along0Mm: 0, along1Mm: 4000, normal: new XYZ(0, -1, 0), perpMm: -290);

        Assert.Equal(1, DimLineCrowding.Measure(line, [line, overlap, endToEnd], []));
        Assert.Equal(-0.693524, DimLineCrowding.Measure(line, [line, offAxis], []), 6);
        Assert.InRange(DimLineCrowding.Measure(line, [line, opposingDirection], []), -1, 0);
    }

    [Fact]
    public void WallCrowdingUsesAxisRegardlessOfThickness()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000);
        PlanWallAxes.Axis wall = Wall(hostId: OtherHost, yMm: 600, halfWidthMm: 200);
        Assert.Equal(-0.44, DimLineCrowding.Measure(line, [line], [wall]), 9);
    }
    [Fact]
    public void OwnWallIsIgnoredAndOtherWallCountsAfterHalfWidth()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000, hosts: [OwnHost]);
        PlanWallAxes.Axis own = Wall(hostId: OwnHost, yMm: 400, halfWidthMm: 0);
        PlanWallAxes.Axis other = Wall(hostId: OtherHost, yMm: -400, halfWidthMm: 0);

        Assert.Equal(1, DimLineCrowding.Measure(line, [line], [own]));
        Assert.Equal(1, DimLineCrowding.Measure(line, [line], [other]));
    }

    [Fact]
    public void LineSeesOnlyItsShiftSide()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000);
        DimLine behind = Line(2, along0Mm: 0, along1Mm: 4000, perpMm: -300);
        DimLine ahead = Line(3, along0Mm: 0, along1Mm: 4000, perpMm: 300);
        DimLine crossing = Line(4, along0Mm: -1000, along1Mm: 1000, direction: new XYZ(0, 1, 0), normal: new XYZ(-1, 0, 0), perpMm: -2000);

        Assert.Equal(1, DimLineCrowding.Measure(line, [line, behind], []));
        Assert.Equal(-0.92, DimLineCrowding.Measure(line, [line, ahead], []), 9);
        Assert.Equal(0.2, DimLineCrowding.Measure(line, [line, crossing], []), 9);
    }

    [Theory]
    [InlineData(1600, 0.1)]
    [InlineData(0, 1)]
    [InlineData(4000, 1)]
    public void OwnCrossWallCrowdsInsideTheLineButNotAtItsCorner(double xMm, double expected)
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000, hosts: [OwnHost]);
        PlanWallAxes.Axis cross = new(new XYZ(Mm(xMm), Mm(-200), 0), XYZ.BasisY, Mm(2200), Mm(100), OwnHost);

        Assert.Equal(expected, DimLineCrowding.Measure(line, [line], [cross]), 9);
    }

    [Fact]
    public void ColumnFacesCountOnceByTheNearestFace()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000);
        PlanWallAxes.Axis[] column =
        [
            new(new XYZ(Mm(1800), Mm(800), 0), XYZ.BasisX, Mm(400), 0, OtherHost),
            new(new XYZ(Mm(1800), Mm(1200), 0), XYZ.BasisX, Mm(400), 0, OtherHost),
            new(new XYZ(Mm(1800), Mm(800), 0), XYZ.BasisY, Mm(400), 0, OtherHost),
            new(new XYZ(Mm(2200), Mm(800), 0), XYZ.BasisY, Mm(400), 0, OtherHost),
        ];

        Assert.Equal(0.48352, DimLineCrowding.Measure(line, [line], column), 9);
        Assert.Equal(0.48352, DimLineCrowding.Measure(line, [line], [column[0]]), 9);
    }

    [Fact]
    public void OwnWallAHairOffParallelIsStillTheHost()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000, hosts: [OwnHost]);
        double angle = 0.01 * Math.PI / 180;
        PlanWallAxes.Axis own = new(new XYZ(0, Mm(400), 0), new XYZ(Math.Cos(angle), Math.Sin(angle), 0), Mm(4000), Mm(100), OwnHost);

        Assert.Equal(1, DimLineCrowding.Measure(line, [line], [own]));
    }

    [Fact]
    public void ApplyWritesCrowdingIntoScore()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000);
        DimLine neighbour = Line(2, along0Mm: 0, along1Mm: 4000, perpMm: 300);

        DimLine applied = DimLineCrowding.RecalculateCrowdingAndCrossings(line, [line, neighbour], []);

        Assert.Equal(-0.92, applied.Score!.Value.Crowding, 9);
    }

    [Fact]
    public void CrossingLinesCountButCornerTouchDoesNot()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000);
        DimLine crossing = Line(2, along0Mm: -1000, along1Mm: 1000, direction: new XYZ(0, 1, 0), normal: new XYZ(-1, 0, 0), perpMm: -2000);
        DimLine corner = Line(3, along0Mm: 0, along1Mm: 1000, direction: new XYZ(0, 1, 0), normal: new XYZ(-1, 0, 0), perpMm: -4000);
        DimLine parallel = Line(4, along0Mm: 0, along1Mm: 4000, perpMm: 300);

        Assert.Equal(1, DimLineCrowding.CountCrossings(line, [line, crossing, corner, parallel]));
        Assert.Equal(1, DimLineCrowding.RecalculateCrowdingAndCrossings(line, [line, crossing], []).Score!.Value.LineCrossings);
    }

    [Fact]
    public void ParallelLineInsideTheOutlineHeightCountsAsCrossing()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000);
        line = line with { Score = (line.Score ?? default) with { OutlineHeightFt = Mm(400) } };
        DimLine near = Line(2, along0Mm: 0, along1Mm: 4000, perpMm: 300);
        DimLine far = Line(3, along0Mm: 0, along1Mm: 4000, perpMm: 900);

        Assert.Equal(0, DimLineCrowding.CountCrossings(line, [line, far]));
        Assert.Equal(1, DimLineCrowding.CountCrossings(line, [line, near, far]));
    }

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(1, 0, 0, -0.2)]
    [InlineData(3, 2, 0, -1)]
    [InlineData(9, 0, 0, -1)]
    [InlineData(0, 0, 3, 0.6)]
    [InlineData(0, 0, 9, 1)]
    [InlineData(2, 0, 3, 0.2)]
    public void CollisionBalancesPerpendicularWallsAgainstBlockingHits(int hosts, int crossings, int perpendicular, double expected)
    {
        DimLineScore score = new DimLineScore(0, 0, 0, CollisionCount: hosts) with { LineCrossings = crossings, CrossingWalls = perpendicular };

        Assert.Equal(expected, score.Collision, 9);
    }

    [Fact]
    public void TotalAddsCrowding()
    {
        DimLineScore score = DimLineScore.Calculate(3000, [20], new(double.PositiveInfinity, 0));
        DimLineScore crowded = score with { Crowding = -0.75 };

        Assert.Equal(-0.75, crowded.Total - score.Total, 9);
    }

    [Fact]
    public void WithScoreKeepsCrowding()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000) with
        {
            Score = DimLineScore.Calculate(3000, [20], new(double.PositiveInfinity, 0)) with { Crowding = 0.5 },
        };

        Assert.Equal(0.5, line.WithScore([], 0).Score!.Value.Crowding, 9);
        Assert.Equal(2, (line with { Score = line.Score!.Value with { LineCrossings = 2 } }).WithScore([], 0).Score!.Value.LineCrossings);
    }

    [Fact]
    public void OpenOwnAxisSquareScoresFull()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000, hosts: [OwnHost]);
        PlanWallAxes.Axis own = Wall(OwnHost, yMm: 0, halfWidthMm: 0);

        Assert.Equal(1, DimLineCrowding.Measure(line, [line], [own]));
    }

    [Fact]
    public void SquareStopsAtTheNearestWallFace()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000, hosts: [OwnHost]);
        PlanWallAxes.Axis own = Wall(OwnHost, yMm: 0, halfWidthMm: 0);
        PlanWallAxes.Axis face = Wall(OtherHost, yMm: 1500, halfWidthMm: 100);

        // Both rectangles stop at the face (1400 mm): 1 m × 1.4 m = 1.4 m² → −0.6; probes stay free (axis at 1500 mm) → 1.
        Assert.Equal(0.2, DimLineCrowding.Measure(line, [line], [own, face]), 3);
    }

    [Fact]
    public void TightSquareClampsNearMinusOne()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000, hosts: [OwnHost]);
        PlanWallAxes.Axis own = Wall(OwnHost, yMm: 0, halfWidthMm: 0);
        PlanWallAxes.Axis face = Wall(OtherHost, yMm: 800, halfWidthMm: 0);

        // Depth 800 mm, central strip 1 m: 0.8 m² → −0.867; probes: axis at 800 mm → −0.12.
        Assert.Equal(-0.493, DimLineCrowding.Measure(line, [line], [own, face]), 3);
    }

    [Fact]
    public void SquareGrowsFromTheMeanOwnWallAxis()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000, hosts: [OwnHost, 3]);
        PlanWallAxes.Axis ownBelow = Wall(OwnHost, yMm: 0, halfWidthMm: 0);
        PlanWallAxes.Axis ownAbove = Wall(3, yMm: 600, halfWidthMm: 0);
        PlanWallAxes.Axis face = Wall(OtherHost, yMm: 1200, halfWidthMm: 0);

        // Mean axis at 300 mm: side 850 mm → 0.7225 m² → −0.822; probes from the line: axis at 1200 mm → 0.52.
        Assert.Equal(-0.151, DimLineCrowding.Measure(line, [line], [ownBelow, ownAbove, face]), 3);
    }

    [Fact]
    public void ObstacleAtTheLineEndZeroesTheFullWidthRectangle()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000, hosts: [OwnHost]);
        PlanWallAxes.Axis own = Wall(OwnHost, yMm: 0, halfWidthMm: 0);
        PlanWallAxes.Axis cross = new(new XYZ(Mm(600), 0, 0), XYZ.BasisY, Mm(2000), 0, OtherHost);

        // The wall touches the axis inside the full-width rectangle (depth 0 → area 0 → −1) although the central strip is free; probes 0.26.
        Assert.Equal(-0.37, DimLineCrowding.Measure(line, [line], [own, cross]), 2);
    }

    [Fact]
    public void ObstacleBehindTheOwnAxisDoesNotBoundTheSquare()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000, hosts: [OwnHost]);
        PlanWallAxes.Axis own = Wall(OwnHost, yMm: 0, halfWidthMm: 0);
        PlanWallAxes.Axis behind = Wall(OtherHost, yMm: -1000, halfWidthMm: 0);

        Assert.Equal(1, DimLineCrowding.Measure(line, [line], [own, behind]));
    }

    [Fact]
    public void FullSpanSquareFitsWithoutObstacles()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 1750, hosts: [OwnHost]);
        PlanWallAxes.Axis own = Wall(OwnHost, yMm: 0, halfWidthMm: 0);

        // The only base position of a full-span square is valid when nothing blocks it.
        Assert.Equal(1, DimLineCrowding.Measure(line, [line], [own]));
    }

    [Fact]
    public void CentralStripDepthSetsTheArea()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4025, hosts: [OwnHost]);
        PlanWallAxes.Axis own = Wall(OwnHost, yMm: 0, halfWidthMm: 0);
        PlanWallAxes.Axis face = Wall(OtherHost, yMm: 800, halfWidthMm: 0);

        // Depth 800 mm, central strip 1 m: 0.8 m² → −0.867; probes −0.12.
        Assert.Equal(-0.493, DimLineCrowding.Measure(line, [line], [own, face]), 3);
    }

    private static DimLine Line(
        int trace,
        double along0Mm,
        double along1Mm,
        XYZ? direction = null,
        XYZ? normal = null,
        double perpMm = 0,
        long[]? hosts = null)
        => new(direction ?? XYZ.BasisX, normal ?? XYZ.BasisY, Mm(along0Mm), Mm(along1Mm), Mm(perpMm), [])
        {
            TraceId = trace,
            OwnBoundaryElementIds = [.. (hosts ?? []).Select(static host => new ElementId(host))],
            ScoreGapMm = 3000,
            Score = DimLineScore.Calculate(3000, [20], new(double.PositiveInfinity, 0)),
        };

    private static DimLine Rescore(DimLine line, IReadOnlyList<DimLine> lines)
        => DimLineCrowding.RecalculateCrowdingAndCrossings(line, lines, []);

    [Fact]
    public void OutlinesBoundTheDepthAndOwnHostsAreSkipped()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000, hosts: [OwnHost]);
        PlanWallAxes.Axis own = Wall(OwnHost, yMm: 0, halfWidthMm: 0);
        LabelQuad Quad(double yMm) => new(new LabelPoint(Mm(2000), Mm(yMm)), new LabelPoint(1, 0), Mm(3000), Mm(100));
        var set = new OutlineObstacleSet([own], _ => [(OtherHost, Quad(1500)), (OwnHost, Quad(300))]);

        // The footprint at 1500 mm ± 100 stops both rectangles at 1400 mm: 1.4 m² → −0.6; probes free → 1. The own host footprint is ignored.
        Assert.Equal(0.2, DimLineCrowding.Measure(line, [line], set), 3);
        Assert.Equal(1400, DimLineCrowding.MeasureRectangleDepthMm(line, [line], set), 3);
    }

    [Fact]
    public void OutlineThatOnlyMeetsTheLineEndDoesNotBoundTheDepth()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000, hosts: [OwnHost]);
        PlanWallAxes.Axis own = Wall(OwnHost, yMm: 0, halfWidthMm: 0);
        var set = new OutlineObstacleSet([own], _ => [(OtherHost, new LabelQuad(new LabelPoint(Mm(4100), Mm(1000)), new LabelPoint(1, 0), Mm(100), Mm(1000)))]);

        Assert.Equal(5000, DimLineCrowding.MeasureRectangleDepthMm(line, [line], set), 3);
    }

    [Fact]
    public void GapMeasuresToTheOutlineFaceAndIgnoresTheOutlineUnderTheLine()
    {
        var span = new RoomLineCornerJoin.AxisSpan(XYZ.BasisX, XYZ.BasisY, 0, Mm(4000), 0);
        LabelQuad Quad(double yMm, double halfHeightMm) => new(new LabelPoint(Mm(2000), Mm(yMm)), new LabelPoint(1, 0), Mm(3000), Mm(halfHeightMm));
        var set = new OutlineObstacleSet([], _ => [(OtherHost, Quad(1500, 100)), (OwnHost, Quad(0, 100))]);

        // The face of the wall ahead is at 1400 mm; the footprint the axis passes through bounds nothing.
        Assert.Equal(1400, PlanWallAxes.MeasureScoreGapMm(span, set));
    }

    [Theory]
    [InlineData(1100, 2900, 1000, 1000)]
    [InlineData(0, 4000, 950, 900)]
    public void WallOpeningBoundsDepthAtTheAxisAndSolidSectionsAtTheFace(
        double startMm, double endMm, int gapMm, double depthMm)
    {
        DimLine line = Line(1, startMm, endMm, hosts: [OwnHost]);
        PlanWallAxes.Axis own = Wall(OwnHost, yMm: 0, halfWidthMm: 0);
        PlanWallAxes.Axis wall = Wall(OtherHost, yMm: 1000, halfWidthMm: 100);
        var axis = new LabelPoint(1, 0);
        (double A, double B)[] solidSpans = [(0, Mm(1000)), (Mm(3000), Mm(4000))];
        LabelQuad[] openingAxes = LabelWallSection.OpeningAxes(0, Mm(4000), solidSpans, axis, Mm(1000));
        var set = new OutlineObstacleSet([own, wall], _ =>
        [
            (OtherHost, new LabelQuad(new LabelPoint(Mm(500), Mm(1000)), axis, Mm(500), Mm(100))),
            (OtherHost, new LabelQuad(new LabelPoint(Mm(3500), Mm(1000)), axis, Mm(500), Mm(100))),
            .. openingAxes.Select(frame => (OtherHost, frame)),
        ]);

        Assert.Equal(gapMm, PlanWallAxes.MeasureScoreGapMm(line.Span, set));
        Assert.Equal(depthMm, DimLineCrowding.MeasureRectangleDepthMm(line, [line], set), 3);
        double areaScore = (2 * DimLineScore.NormalizeRange(depthMm / 1000, 0.5, 5)) - 1;
        Assert.Equal((0.2 + areaScore) / 2, DimLineCrowding.Measure(line, [line], set), 3);
    }

    [Fact]
    public void PerpendicularOpeningAxisBoundsDepthInsideTheSpan()
    {
        DimLine line = Line(1, 0, 4000);
        var axis = new LabelPoint(0, 1);
        LabelQuad inside = new(new LabelPoint(Mm(2000), Mm(1500)), axis, Mm(500), 0);
        LabelQuad atEnd = new(new LabelPoint(0, Mm(500)), axis, Mm(250), 0);
        var set = new OutlineObstacleSet([], _ => [(OtherHost, inside), (OtherHost, atEnd)]);

        Assert.Equal(1000, DimLineCrowding.MeasureRectangleDepthMm(line, [line], set), 3);
    }

    [Fact]
    public void GapClosesOverAForeignColumnOnTheAxisAndIgnoresASliverOverlap()
    {
        var span = new RoomLineCornerJoin.AxisSpan(XYZ.BasisX, XYZ.BasisY, 0, Mm(4000), 0);
        LabelQuad Box(double xMm, double halfWidthMm) => new(new LabelPoint(Mm(xMm), 0), new LabelPoint(1, 0), Mm(halfWidthMm), Mm(halfWidthMm));

        // A 1000 mm column across the axis leaves no gap under it; the mean over the line is cut, not left at the cap.
        var column = new OutlineObstacleSet([], _ => [(OtherHost, Box(2000, 500))]);
        Assert.InRange(PlanWallAxes.MeasureScoreGapMm(span, column), 1, 9999);

        // An outline overlapping the line end by 8 mm bounds nothing.
        var sliver = new OutlineObstacleSet([], _ => [(OtherHost, new LabelQuad(new LabelPoint(Mm(4000 + 92), Mm(1000)), new LabelPoint(1, 0), Mm(100), Mm(100)))]);
        Assert.Equal(int.MaxValue, PlanWallAxes.MeasureScoreGapMm(span, sliver));
    }

    private static PlanWallAxes.Axis Wall(long hostId, double yMm, double halfWidthMm)
        => new(new XYZ(0, Mm(yMm), 0), XYZ.BasisX, Mm(4000), Mm(halfWidthMm), hostId);

    private static double Mm(double millimeters) => UnitManager.MmToFoot(millimeters);
}
