using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;
using static AutoDimensionModule.Tests.TestUnits;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimLineCrowdingTests
{
    private const long OwnHost = 1;
    private const long OtherHost = 2;

    [Theory]
    [InlineData(299, 3000)]
    [InlineData(300, 2850)]
    [InlineData(700, 2650)]
    public void GapWeightsColumnBetweenProbes(double width, int expected)
    {
        DimLine line = Line(1, 0, 5000);
        LabelQuad column = new(new LabelPoint(Mm(1000), Mm(750)), new LabelPoint(1, 0), Mm(width / 2), Mm(250));
        var set = new OutlineObstacleSet([], _ => [(OtherHost, column)]);

        int gap = PlanWallAxes.MeasureScoreGapMm(line.Span, set, weightedGap: true);
        Assert.Equal(expected, Math.Min(3000, gap));
    }

    [Fact]
    public void GapSplitsAtNearestFaceChangesAndDepthCap()
    {
        Assert.Equal(2.5, MeanDepthProfile.WeightedGap([new(0, 4, 1, 5)], 0, 4, 3), 9);
        Assert.Equal(1, MeanDepthProfile.WeightedGap([new(0, 4, 0, 4), new(0, 4, 4, 0)], 0, 4, 3), 9);
    }

    [Theory]
    [InlineData(800, 1200, 2800)]
    [InlineData(350, 649, 3000)]
    [InlineData(4701, 6000, 3000)]
    [InlineData(4700, 6000, 2850)]
    [InlineData(850, 1150, 2850)]
    [InlineData(750, 1250, 2750)]
    [InlineData(650, 1350, 2650)]
    public void GapWeightsOnlyOverlapsOfAtLeast300Mm(double start, double end, double expectedMm)
    {
        DimLine line = Line(1, 0, 5000);
        DimLine ahead = Line(2, start, end, perpMm: 500);

        Assert.Equal(DimLineScore.GapShare(expectedMm), Rescore(line, [line, ahead]).Score!.Value.Gap, 9);
    }

    [Fact]
    public void GapCountsOverlappingNeighboursOnceAtTheNearestDepth()
    {
        DimLine line = Line(1, 0, 5000);
        DimLine far = Line(2, 750, 1750, perpMm: 1000);
        DimLine near = Line(3, 1250, 2250, perpMm: 500);

        // 3500 mm open, 500 mm at 1000, 1000 mm at 500.
        Assert.Equal(DimLineScore.GapShare(2300), Rescore(line, [line, far, near]).Score!.Value.Gap, 9);
        Assert.Equal(DimLineScore.GapShare(2300), Rescore(line, [line, near, far]).Score!.Value.Gap, 9);
    }

    [Fact]
    public void LoneLineHasNoCrowding()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000);

        Assert.Equal(1, DimLineCrowding.Measure(line, [line], new AxisObstacleList([])));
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

        Assert.Equal(0, DimLineCrowding.Measure(line, [line, crossing], new AxisObstacleList([])), 9);
    }

    [Fact]
    public void ParallelNeighbourBoundsTheAreaByDistance()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000);
        DimLine neighbour = Line(2, along0Mm: 0, along1Mm: 4000, perpMm: 300);

        Assert.Equal(RoomlessScore(0.8), DimLineCrowding.Measure(line, [line, Line(2, along0Mm: 0, along1Mm: 4000, normal: new XYZ(0, -1, 0), perpMm: -200)], new AxisObstacleList([])), 9);
        Assert.Equal(RoomlessScore(1), DimLineCrowding.Measure(line, [line, Line(2, along0Mm: 0, along1Mm: 4000, normal: new XYZ(0, -1, 0), perpMm: -250)], new AxisObstacleList([])), 9);
        Assert.Equal(RoomlessScore(1.2), DimLineCrowding.Measure(line, [line, neighbour], new AxisObstacleList([])), 9);
        Assert.Equal(RoomlessScore(3.5), DimLineCrowding.Measure(line, [line, Line(2, along0Mm: 0, along1Mm: 4000, perpMm: 875)], new AxisObstacleList([])), 9);
        Assert.Equal(1, DimLineCrowding.Measure(line, [line, Line(2, along0Mm: 0, along1Mm: 4000, perpMm: 1500)], new AxisObstacleList([])), 9);
        Assert.Equal(1, DimLineCrowding.Measure(line, [line, Line(2, along0Mm: 0, along1Mm: 4000, perpMm: 2000)], new AxisObstacleList([])), 9);
    }

    [Fact]
    public void LinesOutsideAlongRangeAreNotCrowding()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 1000);
        DimLine corner = Line(2, along0Mm: 0, along1Mm: 2000, direction: new XYZ(0, 1, 0), normal: new XYZ(-1, 0, 0), perpMm: -1000);
        DimLine beyondEnd = Line(3, along0Mm: 0, along1Mm: 2000, direction: new XYZ(0, 1, 0), normal: new XYZ(-1, 0, 0), perpMm: -1200);
        DimLine parallelAhead = Line(4, along0Mm: 1100, along1Mm: 3000, perpMm: 300);
        DimLine inside = Line(5, along0Mm: 0, along1Mm: 2000, direction: new XYZ(0, 1, 0), normal: new XYZ(-1, 0, 0), perpMm: -800);

        Assert.Equal(1, DimLineCrowding.Measure(line, [line, corner, beyondEnd, parallelAhead], new AxisObstacleList([])));
        Assert.Equal(0, DimLineCrowding.Measure(line, [line, inside], new AxisObstacleList([])), 9);
    }

    [Fact]
    public void SameAxisNeighbourIsNotCrowding()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000);
        DimLine overlap = Line(2, along0Mm: 1000, along1Mm: 3000, perpMm: 290);
        DimLine endToEnd = Line(3, along0Mm: 4500, along1Mm: 8000);
        DimLine offAxis = Line(4, along0Mm: 1000, along1Mm: 3000, perpMm: 300);
        DimLine opposingDirection = Line(5, along0Mm: 0, along1Mm: 4000, normal: new XYZ(0, -1, 0), perpMm: -290);

        Assert.Equal(1, DimLineCrowding.Measure(line, [line, overlap, endToEnd], new AxisObstacleList([])));
        Assert.Equal(RoomlessScore(1.2), DimLineCrowding.Measure(line, [line, offAxis], new AxisObstacleList([])), 6);
        Assert.Equal(RoomlessScore(1.16), DimLineCrowding.Measure(line, [line, opposingDirection], new AxisObstacleList([])), 9);
    }

    [Fact]
    public void WallThicknessReducesFreeArea()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000);
        PlanWallAxes.Axis wall = Wall(hostId: OtherHost, yMm: 600, halfWidthMm: 200);
        Assert.Equal(RoomlessScore(1.6), DimLineCrowding.Measure(line, [line], new AxisObstacleList([wall])), 9);
    }
    [Fact]
    public void OwnWallIsIgnoredAndOtherWallCountsAfterHalfWidth()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000, hosts: [OwnHost]);
        PlanWallAxes.Axis own = Wall(hostId: OwnHost, yMm: 400, halfWidthMm: 0);
        PlanWallAxes.Axis other = Wall(hostId: OtherHost, yMm: -400, halfWidthMm: 0);

        Assert.Equal(1, DimLineCrowding.Measure(line, [line], new AxisObstacleList([own])));
        Assert.Equal(1, DimLineCrowding.Measure(line, [line], new AxisObstacleList([other])));
    }

    [Fact]
    public void LineSeesOnlyItsShiftSide()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000);
        DimLine behind = Line(2, along0Mm: 0, along1Mm: 4000, perpMm: -300);
        DimLine ahead = Line(3, along0Mm: 0, along1Mm: 4000, perpMm: 300);
        DimLine crossing = Line(4, along0Mm: -1000, along1Mm: 1000, direction: new XYZ(0, 1, 0), normal: new XYZ(-1, 0, 0), perpMm: -2000);

        Assert.Equal(1, DimLineCrowding.Measure(line, [line, behind], new AxisObstacleList([])));
        Assert.Equal(RoomlessScore(1.2), DimLineCrowding.Measure(line, [line, ahead], new AxisObstacleList([])), 9);
        Assert.Equal(0, DimLineCrowding.Measure(line, [line, crossing], new AxisObstacleList([])), 9);
    }

    [Theory]
    [InlineData(1600, 0)]
    [InlineData(0, 1)]
    [InlineData(4000, 1)]
    public void OwnCrossWallCrowdsInsideTheLineButNotAtItsCorner(double xMm, double expected)
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000, hosts: [OwnHost]);
        PlanWallAxes.Axis cross = new(new XYZ(Mm(xMm), Mm(-200), 0), XYZ.BasisY, Mm(2200), Mm(100), OwnHost);

        Assert.Equal(expected, DimLineCrowding.Measure(line, [line], new AxisObstacleList([cross])), 9);
    }

    [Fact]
    public void OnlyTheNearestColumnFaceBoundsTheArea()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000);
        PlanWallAxes.Axis[] column =
        [
            new(new XYZ(Mm(1800), Mm(800), 0), XYZ.BasisX, Mm(400), 0, OtherHost),
            new(new XYZ(Mm(1800), Mm(1200), 0), XYZ.BasisX, Mm(400), 0, OtherHost),
            new(new XYZ(Mm(1800), Mm(800), 0), XYZ.BasisY, Mm(400), 0, OtherHost),
            new(new XYZ(Mm(2200), Mm(800), 0), XYZ.BasisY, Mm(400), 0, OtherHost),
        ];

        Assert.Equal(RoomlessScore(3.2), DimLineCrowding.Measure(line, [line], new AxisObstacleList(column)), 9);
        Assert.Equal(RoomlessScore(3.2), DimLineCrowding.Measure(line, [line], new AxisObstacleList([column[0]])), 9);
    }

    [Fact]
    public void OwnWallAHairOffParallelIsStillTheHost()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000, hosts: [OwnHost]);
        double angle = 0.01 * Math.PI / 180;
        PlanWallAxes.Axis own = new(new XYZ(0, Mm(400), 0), new XYZ(Math.Cos(angle), Math.Sin(angle), 0), Mm(4000), Mm(100), OwnHost);

        Assert.Equal(1, DimLineCrowding.Measure(line, [line], new AxisObstacleList([own])));
    }

    [Fact]
    public void ApplyWritesCrowdingIntoScore()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000);
        DimLine neighbour = Line(2, along0Mm: 0, along1Mm: 4000, perpMm: 300);

        DimLine applied = DimLineCrowding.RecalculateCrowdingAndCrossings(line, [line, neighbour], new AxisObstacleList([]));

        Assert.Equal(RoomlessScore(1.2), applied.Score!.Value.Crowding, 9);
    }

    [Fact]
    public void CrossingLinesCountButCornerTouchDoesNot()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000);
        DimLine crossing = Line(2, along0Mm: -1000, along1Mm: 1000, direction: new XYZ(0, 1, 0), normal: new XYZ(-1, 0, 0), perpMm: -2000);
        DimLine corner = Line(3, along0Mm: 0, along1Mm: 1000, direction: new XYZ(0, 1, 0), normal: new XYZ(-1, 0, 0), perpMm: -4000);
        DimLine parallel = Line(4, along0Mm: 0, along1Mm: 4000, perpMm: 300);

        Assert.Equal(1, DimLineCrowding.CountCrossings(line, [line, crossing, corner, parallel]));
        Assert.Equal(1, DimLineCrowding.RecalculateCrowdingAndCrossings(line, [line, crossing], new AxisObstacleList([])).Score!.Value.LineCrossings);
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
    [InlineData(4, 0, 5, 0.2)]
    [InlineData(5, 0, 5, -0.2)]
    [InlineData(2, 3, 20, -0.2)]
    [InlineData(5, 1, 5, -1d / 3)]
    [InlineData(8, 0, 20, -0.5)]
    [InlineData(9, 0, 20, -5d / 9)]
    [InlineData(100, 0, 20, -0.96)]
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
    public void OpenOwnAxisScoresFull()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000, hosts: [OwnHost]);
        PlanWallAxes.Axis own = Wall(OwnHost, yMm: 0, halfWidthMm: 0);

        Assert.Equal(1, DimLineCrowding.Measure(line, [line], new AxisObstacleList([own])));
    }

    [Fact]
    public void FreeAreaStopsAtTheNearestWallFace()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000, hosts: [OwnHost]);
        PlanWallAxes.Axis own = Wall(OwnHost, yMm: 0, halfWidthMm: 0);
        PlanWallAxes.Axis face = Wall(OtherHost, yMm: 1500, halfWidthMm: 100);

        // A line 4 m long with 1.4 m of depth has 5.6 square metres of free area.
        Assert.Equal(1, DimLineCrowding.Measure(line, [line], new AxisObstacleList([own, face])), 9);
    }

    [Fact]
    public void FreeAreaClampsAtHalfASquareMetre()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000, hosts: [OwnHost]);
        PlanWallAxes.Axis own = Wall(OwnHost, yMm: 0, halfWidthMm: 0);
        PlanWallAxes.Axis face = Wall(OtherHost, yMm: 125, halfWidthMm: 0);

        // A line 4 m long with 125 mm of depth has half a square metre of free area.
        Assert.Equal(0, DimLineCrowding.Measure(line, [line], new AxisObstacleList([own, face])), 9);
    }

    [Fact]
    public void DepthStartsAtTheMeanOwnWallAxis()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000, hosts: [OwnHost, 3]);
        PlanWallAxes.Axis ownBelow = Wall(OwnHost, yMm: 0, halfWidthMm: 0);
        PlanWallAxes.Axis ownAbove = Wall(3, yMm: 600, halfWidthMm: 0);
        PlanWallAxes.Axis face = Wall(OtherHost, yMm: 1200, halfWidthMm: 0);

        // Depth from the mean axis at 300 mm is 900 mm.
        Assert.Equal(RoomlessScore(3.6), DimLineCrowding.Measure(line, [line], new AxisObstacleList([ownBelow, ownAbove, face])), 9);
    }

    [Fact]
    public void ObstacleAtTheLineEndZeroesTheFullWidthRectangle()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000, hosts: [OwnHost]);
        PlanWallAxes.Axis own = Wall(OwnHost, yMm: 0, halfWidthMm: 0);
        PlanWallAxes.Axis cross = new(new XYZ(Mm(600), 0, 0), XYZ.BasisY, Mm(2000), 0, OtherHost);

        // The wall touches the base within the span and blocks the rectangle.
        Assert.Equal(0, DimLineCrowding.Measure(line, [line], new AxisObstacleList([own, cross])), 9);
    }

    [Fact]
    public void ObstacleBehindTheOwnAxisDoesNotBoundFreeArea()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000, hosts: [OwnHost]);
        PlanWallAxes.Axis own = Wall(OwnHost, yMm: 0, halfWidthMm: 0);
        PlanWallAxes.Axis behind = Wall(OtherHost, yMm: -1000, halfWidthMm: 0);

        Assert.Equal(1, DimLineCrowding.Measure(line, [line], new AxisObstacleList([own, behind])));
    }

    [Fact]
    public void UnobstructedFullSpanUsesEnoughDepthToScoreFull()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 1750, hosts: [OwnHost]);
        PlanWallAxes.Axis own = Wall(OwnHost, yMm: 0, halfWidthMm: 0);

        // There is enough depth to reach the top of the area scale.
        Assert.Equal(1, DimLineCrowding.Measure(line, [line], new AxisObstacleList([own])));
    }

    [Fact]
    public void FreeAreaUsesTheWholeLineLength()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4025, hosts: [OwnHost]);
        PlanWallAxes.Axis own = Wall(OwnHost, yMm: 0, halfWidthMm: 0);
        PlanWallAxes.Axis face = Wall(OtherHost, yMm: 800, halfWidthMm: 0);

        // Use the entire 4.025 m span at a depth of 800 mm.
        Assert.Equal(RoomlessScore(3.22), DimLineCrowding.Measure(line, [line], new AxisObstacleList([own, face])), 9);
    }

    [Theory]
    [InlineData(3000, 1)]
    [InlineData(2250, 1)]
    [InlineData(1500, 0.5)]
    [InlineData(750, -0.444444444)]
    [InlineData(500, -0.666666667)]
    public void CrowdingAveragesAreaAndRatioToDistinctRoomAreas(double depthMm, double expected)
    {
        var room = new RoomRef(new ElementId(11), SquareMetresInSquareFeet(6));
        var entered = new RoomRef(new ElementId(12), SquareMetresInSquareFeet(3));
        DimLine line = Line(1, 0, 4000) with { Rooms = [room], EnteredRooms = [room, entered] };
        PlanWallAxes.Axis wall = Wall(OtherHost, depthMm, 0);

        Assert.Equal(expected, DimLineCrowding.Measure(line, [line], new AxisObstacleList([wall])), 9);
    }

    [Fact]
    public void RoomRatioCanRequireMoreThanFiveMetresOfDepth()
    {
        var room = new RoomRef(new ElementId(11), SquareMetresInSquareFeet(120));
        DimLine line = Line(1, 0, 4000) with { Rooms = [room] };
        PlanWallAxes.Axis wall = Wall(OtherHost, 20000, 0);

        Assert.Equal(0.5, DimLineCrowding.Measure(line, [line], new AxisObstacleList([wall])), 9);
        Assert.Equal(1, DimLineCrowding.Measure(line, [line], new AxisObstacleList([])), 9);
    }

    [Fact]
    public void CrowdingUsesTheNeighbourOutlineWhenTheAxisIsBehindTheLine()
    {
        DimLine line = Line(1, 0, 4000);
        DimLine other = Line(2, 0, 4000, perpMm: -400);
        other = other with { Score = other.Score!.Value with { OutlineHeightFt = Mm(600) } };

        Assert.Equal(0, DimLineCrowding.Measure(line, [line, other], new AxisObstacleList([])), 9);
    }

    [Fact]
    public void SmallOutlineNearTheEndLimitsTheFullSpan()
    {
        DimLine line = Line(1, 0, 4000);
        var obstacle = new LabelQuad(new LabelPoint(Mm(15), Mm(500)), new LabelPoint(1, 0), Mm(4), Mm(100));
        var walls = new OutlineObstacleSet([], _ => [], _ => [(OtherHost, obstacle)]);

        Assert.Equal(RoomlessScore(1.6), DimLineCrowding.Measure(line, [line], walls), 9);
    }

    [Fact]
    public void ObliqueOutlineDepthUsesOnlyThePartInsideTheSpan()
    {
        DimLine line = Line(1, 0, 4000);
        double diagonal = Math.Sqrt(0.5);
        var outline = new LabelQuad(new LabelPoint(Mm(4000), Mm(1000)), new LabelPoint(diagonal, -diagonal), Mm(1000) / diagonal, 0);
        var walls = new OutlineObstacleSet([], _ => [(OtherHost, outline)]);

        Assert.Equal(RoomlessScore(4), DimLineCrowding.Measure(line, [line], walls), 9);
    }

    [Fact]
    public void ZeroRoomAreaStillContributesTheFullRatioScore()
    {
        DimLine line = Line(1, 0, 4000) with { Rooms = [new RoomRef(new ElementId(11), 0)] };
        PlanWallAxes.Axis wall = Wall(OtherHost, yMm: 500, halfWidthMm: 0);

        Assert.Equal(1.0 / 3, DimLineCrowding.Measure(line, [line], new AxisObstacleList([wall])), 9);
    }

    private static double RoomlessScore(double squareMetres)
        => DimLineScore.NormalizeRange(squareMetres, 0.5, 5);

    private static double SquareMetresInSquareFeet(double squareMetres)
        => squareMetres / UnitManager.FootSqToMeterSq(1);

    [Theory]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(120)]
    public void IndexedRefreshMatchesFullScanForRotatedAndUnscoredNeighbours(int count)
    {
        var random = new Random(1703);
        var lines = new List<DimLine>();
        for (int i = 0; i < count; i++)
        {
            double angle = (i % 8) * Math.PI / 4;
            var direction = new XYZ(Math.Cos(angle), Math.Sin(angle), 0);
            var normal = new XYZ(-direction.Y, direction.X, 0);
            DimLine line = Line(i + 1, -random.Next(100, 12000), random.Next(100, 12000),
                direction, normal, random.Next(-25000, 25000));
            lines.Add(line with { Score = i % 9 == 0 ? null : line.Score!.Value with { OutlineHeightFt = Mm(random.Next(0, 2500)) } });
        }

        AssertMatchesScan(lines);
        lines.Reverse();
        AssertMatchesScan(lines);
    }

    [Fact]
    public void IndexedRefreshIncludesDistantRoomObstaclesAndTextBeyondTheAxis()
    {
        DimLine shortLine = Line(1, 0, 500) with { Rooms = [new RoomRef(new ElementId(100), 200)] };
        DimLine far = Line(2, 0, 500, perpMm: 9000) with { Score = null };
        DimLine longLine = Line(3, 15000, 20000);
        DimLine tall = Line(4, 15000, 20000, normal: new XYZ(0, -1, 0), perpMm: -4000);
        tall = tall with { Score = tall.Score!.Value with { OutlineHeightFt = Mm(4500) } };
        DimLine[] lines = [shortLine, far, longLine, tall, .. Enumerable.Range(5, 20).Select(i => Line(i, 30000, 32000, perpMm: i * 1000))];
        AssertMatchesScan(lines);
        Assert.True(Rescore(shortLine, lines).Score!.Value.Crowding < 1);
        Assert.Equal(1, Rescore(longLine, lines).Score!.Value.LineCrossings);
    }

    [Fact]
    public void ExtraObstaclesNeverImproveCollisionAndHeavyClutterCannotBeCancelled()
    {
        for (int walls = 0; walls <= 10; walls++)
        {
            double previous = 1;
            for (int hits = 0; hits <= 100; hits++)
            {
                var score = new DimLineScore(0, 0, 0, CollisionCount: hits) { CrossingWalls = walls };
                Assert.InRange(score.Collision, -1, previous);
                if (hits >= DimLineScore.WorstCollisions)
                {
                    Assert.True(score.Collision < 0);
                }

                previous = score.Collision;
            }
        }
    }

    private static void AssertMatchesScan(IReadOnlyList<DimLine> lines)
    {
        List<DimLine> indexed = DimLineCrowding.RecalculateCrowdingAndCrossings(lines, new AxisObstacleList([]));
        Assert.Equal(lines.Select(line => line.TraceId), indexed.Select(line => line.TraceId));
        Assert.Equal(lines.Select(line => Rescore(line, lines).Score), indexed.Select(line => line.Score));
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
        => DimLineCrowding.RecalculateCrowdingAndCrossings(line, lines, new AxisObstacleList([]));

    [Fact]
    public void OutlinesBoundTheDepthAndOwnHostsAreSkipped()
    {
        DimLine line = Line(1, along0Mm: 0, along1Mm: 4000, hosts: [OwnHost]);
        PlanWallAxes.Axis own = Wall(OwnHost, yMm: 0, halfWidthMm: 0);
        LabelQuad Quad(double yMm) => new(new LabelPoint(Mm(2000), Mm(yMm)), new LabelPoint(1, 0), Mm(3000), Mm(100));
        var set = new OutlineObstacleSet([own], _ => [(OtherHost, Quad(1500)), (OwnHost, Quad(300))]);

        // The foreign footprint leaves 1400 mm of depth across the 4 m span.
        Assert.Equal(1, DimLineCrowding.Measure(line, [line], set), 9);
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
        Assert.Equal(RoomlessScore((endMm - startMm) * depthMm / 1_000_000), DimLineCrowding.Measure(line, [line], set), 9);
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
}
