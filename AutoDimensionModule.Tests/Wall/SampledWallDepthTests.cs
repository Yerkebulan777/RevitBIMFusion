using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Rooms;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Settings;
using AutoDimensionModule.Walls;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class SampledWallDepthTests
{
    [Theory]
    [InlineData(0, 100)]
    [InlineData(700, 800)]
    [InlineData(2900, 3000)]
    public void NoiseBetweenProbesDoesNotControlShiftOrProportion(double startMm, double endMm)
    {
        DimLine line = Line(3000);
        PlanWallAxes.Axis[] walls = [Wall(0, 3000, 3000), Wall(startMm, endMm, 500)];

        Assert.Equal(3000, PlanWallAxes.MeasureMeanAxisGapMm(line.Span, walls));
        Assert.Equal(3000, Scoring(walls).WithWallAxisGap(line).WallAxisGapMm);
    }

    [Fact]
    public void OneNoisyProbeContributesOneValueToMean()
    {
        PlanWallAxes.Axis[] walls = [Wall(0, 3000, 3000), Wall(1400, 1600, 500)];

        Assert.Equal(2167, PlanWallAxes.MeasureMeanAxisGapMm(Line(3000).Span, walls));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DistantAndOpenProbesAreCappedBeforeAveraging(bool open)
    {
        PlanWallAxes.Axis[] walls = open ? [Wall(0, 2000, 2000)] : [Wall(0, 2000, 2000), Wall(2000, 4000, 20000)];

        Assert.Equal(6000, PlanWallAxes.MeasureMeanAxisGapMm(Line(4000).Span, walls));
    }

    [Fact]
    public void ConfiguredStepControlsTheSameProbesForShiftAndProportion()
    {
        double oldStep = DimensionThresholds.AlongProbeStepMm;
        PlanWallAxes.Axis[] walls = [Wall(0, 3000, 3000), Wall(700, 800, 500)];
        try
        {
            DimensionThresholds.AlongProbeStepMm = 1000;
            Assert.Equal(3000, PlanWallAxes.MeasureMeanAxisGapMm(Line(3000).Span, walls));
            DimensionThresholds.AlongProbeStepMm = 500;
            Assert.Equal(2583, PlanWallAxes.MeasureMeanAxisGapMm(Line(3000).Span, walls));
        }
        finally
        {
            DimensionThresholds.AlongProbeStepMm = oldStep;
        }
    }

    [Theory]
    [InlineData(6000, 6000)]
    [InlineData(10000, 10000)]
    [InlineData(10001, 10000)]
    [InlineData(20000, 10000)]
    public void DepthCapsEachProbeAtTenMeters(double depthMm, int expected)
        => Assert.Equal(expected, PlanWallAxes.MeasureMeanAxisGapMm(Line(2000).Span, [Wall(0, 2000, depthMm)]));

    [Theory]
    [InlineData(false, 0.941062434)]
    [InlineData(true, -1.0)]
    public void ProportionUsesMeanDepthFromAllProbes(bool reverse, double expected)
    {
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [],
            [Wall(0, 1000, 5000), Wall(1000, 2000, 20000), Wall(0, 2000, -5000)], new TraceIds());
        DimLine line = Line(2000);
        if (reverse)
        {
            line = line with { ShiftNormal = line.ShiftNormal.Negate() };
        }
        Assert.Equal(expected, context.CalculateMergeScoreUpperBound(line).Proportion, 9);
    }

    [Fact]
    public void ShiftDepthIncludesOtherDimensionLinesAtTheSameProbes()
    {
        DimLine source = Line(3000) with { TraceId = 1 };
        DimLine other = Line(3000) with { TraceId = 2, AlongMin = UnitManager.MmToFoot(1000), AlongMax = UnitManager.MmToFoot(2000), PerpOffset = UnitManager.MmToFoot(1000) };
        PlanWallAxes.Axis[] walls = [Wall(0, 3000, 4000)];

        Assert.Equal(4000, PlanWallAxes.MeasureMeanAxisGapMm(source.Span, walls));
        Assert.Equal(3000, PlanWallAxes.MeasureShiftDepthMm(source, walls, [source, other]));
        Assert.Equal(3000, PlanWallAxes.MeasureShiftDepthMm(source, walls, [other, source]));
    }

    [Fact]
    public void ShiftDepthIgnoresSelfAndLinesBehindShiftNormal()
    {
        DimLine source = Line(3000) with { TraceId = 1 };
        DimLine behind = Line(3000) with { TraceId = 2, PerpOffset = UnitManager.MmToFoot(-500) };
        Assert.Equal(4000, PlanWallAxes.MeasureShiftDepthMm(source, [Wall(0, 3000, 4000)], [source with { }, behind]));
    }

    [Theory]
    [InlineData(999, false)]
    [InlineData(1000, true)]
    [InlineData(1001, true)]
    public void PlacementNeedsOneMeterClearanceEvenForShortParallelObstacles(double distance, bool allowed)
    {
        DimLine source = Line(3000) with { TraceId = 1 };
        DimLine other = Line(3000) with { TraceId = 2, AlongMin = UnitManager.MmToFoot(700), AlongMax = UnitManager.MmToFoot(800), PerpOffset = UnitManager.MmToFoot(distance) };
        Assert.Equal(allowed, PlanWallAxes.HasPlacementClearance(source, [Wall(700, 800, distance)], [source]));
        Assert.Equal(allowed, PlanWallAxes.HasPlacementClearance(source, [], [source, other]));
    }

    [Fact]
    public void FinalMergeMayKeepAnAxisButCannotMoveItTowardACloseWall()
    {
        DimLine source = Line(3000) with { TraceId = 1 };
        PlanWallAxes.Axis[] walls = [Wall(0, 3000, 900)];
        Assert.True(PlanWallAxes.HasMovementClearance(source, source, walls, []));
        Assert.False(PlanWallAxes.HasMovementClearance(source, source with { PerpOffset = UnitManager.MmToFoot(250) }, walls, []));
        Assert.True(PlanWallAxes.HasMovementClearance(source, source with { PerpOffset = UnitManager.MmToFoot(-250) }, walls, []));
    }
    [Fact]
    public void PlacementDoesNotTreatSeparateAxesAsWallFaces()
    {
        DimLine source = Line(3000) with { TraceId = 1 };
        PlanWallAxes.Axis[] faces = [new(new XYZ(UnitManager.MmToFoot(3000), UnitManager.MmToFoot(-100), 0), XYZ.BasisX.Negate(), UnitManager.MmToFoot(3000), 0, 42), Wall(0, 3000, 1500) with { HostId = 42 }];
        Assert.True(PlanWallAxes.HasPlacementClearance(source, faces, [source]));
    }
    [Fact]
    public void GapScoreUsesWallAxisRatherThanWallThickness()
    {
        DimLine source = Line(3000);
        PlanWallAxes.Axis wall = Wall(0, 3000, 1100) with { HalfWidth = UnitManager.MmToFoot(200) };
        Assert.Equal(1100, Scoring([wall]).WithWallAxisGap(source).ScoreGapMm);
    }
    [Fact]
    public void PlacementClearanceUsesWallAxisRatherThanWallThickness()
    {
        DimLine source = Line(3000) with { TraceId = 1 };
        PlanWallAxes.Axis wall = Wall(0, 3000, 1100) with { HalfWidth = UnitManager.MmToFoot(200) };
        Assert.True(PlanWallAxes.HasPlacementClearance(source, [wall], [source]));
    }
    [Fact]
    public void PlacementBlocksCoincidentLinesAndIgnoresWallAxisBehind()
    {
        DimLine source = Line(3000) with { TraceId = 1 };
        DimLine coincident = Line(3000) with { TraceId = 2 };
        PlanWallAxes.Axis wall = Wall(0, 3000, -100) with { HalfWidth = UnitManager.MmToFoot(200) };
        Assert.False(PlanWallAxes.HasPlacementClearance(source, [], [source, coincident]));
        Assert.True(PlanWallAxes.HasPlacementClearance(source, [wall], [source]));
    }

    [Fact]
    public void DimensionLinesCanLimitShiftWithoutWalls()
    {
        DimLine source = Line(3000) with { TraceId = 1 };
        DimLine other = Line(3000) with { TraceId = 2, PerpOffset = UnitManager.MmToFoot(1000) };
        Assert.Equal(1000, PlanWallAxes.MeasureShiftDepthMm(source, [], [source, other]));
    }

    [Fact]
    public void ExtraOffsetIsShareOfCommonWallGap()
    {
        RoomRef room = new(new ElementId(1), 250);
        DimLine source = Line(2500) with { TraceId = 1, Weight = BoundaryWeight.Brickwork, Rooms = [room] };

        DimLine shifted = Assert.Single(RoomOffsetLineBuilder.ApplyOffset([source], Scoring([Wall(0, 3000, 3000)])));

        Assert.Equal(550, UnitManager.FootToWholeMm(shifted.PerpOffset));
    }

    [Fact]
    public void CappedDepthIsMeasuredAgainAtTheCandidateAxis()
    {
        DimLine source = Line(4000) with { TraceId = 1 };
        PlanWallAxes.Axis[] walls = [Wall(0, 2000, 2000), Wall(2000, 4000, 20000)];

        Assert.Equal(6000, PlanWallAxes.MeasureShiftDepthMm(source, walls, []));
        Assert.Equal(5750, PlanWallAxes.MeasureShiftDepthMm(PlanEvaluation.MoveLine(source, 500), walls, []));
    }

    [Fact]
    public void NegativeShiftMeasuresTowardTheNeighborBehindTheOriginalNormal()
    {
        DimLine source = Line(3000) with { TraceId = 1, PerpOffset = UnitManager.MmToFoot(1500) };
        DimLine other = source with { TraceId = 2, PerpOffset = UnitManager.MmToFoot(500) };
        PlanWallAxes.Axis[] walls = [Wall(0, 3000, 6500)];

        Assert.Equal(5000, PlanWallAxes.MeasureShiftDepthMm(source, walls, [source, other]));
        DimLine shifted = DimLineCrowding.ReverseNormal(PlanEvaluation.MoveLine(source, -800));
        Assert.Equal(200, PlanWallAxes.MeasureShiftDepthMm(shifted, walls, [source, other]));
    }

    [Fact]
    public void FixedDimensionAxesAffectShiftButNotWallProportion()
    {
        PlanWallAxes.Axis[] walls = [Wall(0, 3000, 6000), Wall(0, 3000, -6000)];
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [], walls, new TraceIds())
        {
            ShiftObstacles = [.. walls, Wall(0, 3000, 1000)],
        };
        DimLine source = Line(3000);

        Assert.Equal(1000, PlanWallAxes.MeasureShiftDepthMm(source, context.ShiftObstacles, []));
        Assert.Equal(0, context.CalculateMergeScoreUpperBound(source).Proportion, 9);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(45)]
    [InlineData(90)]
    public void NonParallelWallsAndDimensionLinesDoNotLimitDepth(double degrees)
    {
        double angle = degrees * Math.PI / 180;
        XYZ direction = new(Math.Cos(angle), Math.Sin(angle), 0);
        DimLine source = Line(3000) with { TraceId = 1 };
        DimLine other = new(direction, new XYZ(-Math.Sin(angle), Math.Cos(angle), 0), 0,
            UnitManager.MmToFoot(3000), UnitManager.MmToFoot(500), []) { TraceId = 2 };
        PlanWallAxes.Axis oblique = new(new XYZ(0, UnitManager.MmToFoot(500), 0), direction, UnitManager.MmToFoot(3000), 0);
        PlanWallAxes.Axis[] walls = [Wall(0, 3000, 4000), oblique];

        Assert.Equal(4000, PlanWallAxes.MeasureMeanAxisGapMm(source.Span, walls));
        Assert.Equal(4000, PlanWallAxes.MeasureShiftDepthMm(source, walls, [source, other]));
    }

    [Theory]
    [InlineData(0.05, true)]
    [InlineData(0.2, false)]
    [InlineData(179.95, true)]
    [InlineData(179.8, false)]
    public void ParallelToleranceIsTheSameForWallsAndDimensionLines(double degrees, bool included)
    {
        double angle = degrees * Math.PI / 180;
        XYZ direction = new(Math.Cos(angle), Math.Sin(angle), 0);
        XYZ normal = new(-direction.Y, direction.X, 0);
        XYZ start = new(UnitManager.MmToFoot(direction.X > 0 ? -1000 : 4000), UnitManager.MmToFoot(1000), 0);
        double along = start.DotProduct(direction);
        double length = UnitManager.MmToFoot(6000);
        DimLine source = Line(3000) with { TraceId = 1 };
        DimLine other = new(direction, normal, along, along + length, start.DotProduct(normal), []) { TraceId = 2 };
        PlanWallAxes.Axis near = new(start, direction, length, 0);
        PlanWallAxes.Axis[] walls = [Wall(0, 3000, 4000)];

        int wallDepth = PlanWallAxes.MeasureMeanAxisGapMm(source.Span, [.. walls, near]);
        int lineDepth = PlanWallAxes.MeasureShiftDepthMm(source, walls, [source, other]);

        Assert.Equal(wallDepth, lineDepth);
        if (included)
        {
            Assert.InRange(wallDepth, 900, 1100);
        }
        else
        {
            Assert.Equal(4000, wallDepth);
        }
    }

    [Theory]
    [InlineData(800, 3000, false, 4000)]
    [InlineData(800, 3000, true, 2933)]
    [InlineData(-500, 3000, true, 4000)]
    public void ScoreGapCountsCrossWallInFrontButNotCornerWall(double fromMm, double toMm, bool crossWalls, int expected)
    {
        PlanWallAxes.Axis cross = new(new XYZ(UnitManager.MmToFoot(1500), UnitManager.MmToFoot(fromMm), 0), XYZ.BasisY,
            UnitManager.MmToFoot(toMm - fromMm), UnitManager.MmToFoot(200));

        Assert.Equal(expected, Depth(Line(3000).Span, [Wall(0, 3000, 4000), cross], crossWalls));
    }

    [Theory]
    [InlineData(1000, 1000, 0, false, 4000)]
    [InlineData(1000, 1000, 0, true, 3167)]
    [InlineData(1450, 1000, 0, true, 3017)]
    [InlineData(1450, 1000, 200, true, 2983)]
    [InlineData(0, -500, 0, true, 2667)]
    public void ScoreGapCountsObliqueWallByItsPartInFront(double xMm, double yMm, double halfWidthMm, bool crossWalls, int expected)
    {
        double length = UnitManager.MmToFoot(1000 * Math.Sqrt(2));
        PlanWallAxes.Axis oblique = new(new XYZ(UnitManager.MmToFoot(xMm), UnitManager.MmToFoot(yMm), 0),
            new XYZ(1, 1, 0).Normalize(), length, UnitManager.MmToFoot(halfWidthMm));

        Assert.Equal(expected, Depth(Line(3000).Span, [Wall(0, 3000, 4000), oblique], crossWalls));
    }

    private static int Depth(RoomLineCornerJoin.AxisSpan span, PlanWallAxes.Axis[] walls, bool crossWalls)
        => crossWalls ? PlanWallAxes.MeasureScoreGapMm(span, new AxisObstacleList(walls)) : PlanWallAxes.MeasureMeanAxisGapMm(span, walls);

    [Fact]
    public void ScoreGapCountsColumnFacesButShiftDoesNot()
    {
        PlanWallAxes.Axis[] walls = [Wall(0, 3000, 4000)];
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [], walls, new TraceIds())
        {
            GapObstacles = new AxisObstacleList([.. walls, Wall(1200, 1800, 800), Wall(1200, 1800, 1200)]),
        };

        DimLine measured = context.WithWallAxisGap(Line(3000));
        Assert.Equal(2560, measured.ScoreGapMm);
        Assert.Equal(2933, context.MeasureGapMm(measured.Span));
        Assert.Equal(4000, measured.WallAxisGapMm);
        Assert.Equal(4000, PlanWallAxes.MeasureShiftDepthMm(Line(3000), context.ShiftObstacles, []));
    }

    [Fact]
    public void GapCapsOpenProbesBeforeAveraging()
    {
        var context = Scoring([Wall(0, 3000, 300)]);
        DimLine line = Line(5000);

        Assert.Equal(4180, context.MeasureGapMm(line.Span));
        DimLine measured = context.WithWallAxisGap(line);
        Assert.Equal(1380, measured.ScoreGapMm);
        Assert.Equal(-0.2, DimLineScore.GapShare(measured.ScoreGapMm), 9);
        Assert.Equal(4180, PlanWallAxes.MeasureTextGapMm(line.Span, context.GapObstacles), 6);
    }

    [Fact]
    public void ScoreGapLooksOnlyForwardNotBehind()
    {
        DimLine line = Line(3000);

        Assert.Equal(1000, Scoring([Wall(0, 3000, 1000), Wall(0, 3000, -3000)]).WithWallAxisGap(line).ScoreGapMm);
    }

    [Fact]
    public void GapIgnoresCollinearOnAxisWallWithinTolerance()
    {
        DimLine line = Line(3000);
        PlanWallAxes.Axis onAxisPositiveNoise = new(new XYZ(0, 1e-12, 0), XYZ.BasisX, UnitManager.MmToFoot(3000), 0);
        PlanWallAxes.Axis backWall = Wall(0, 3000, 4000);

        Assert.Equal(4000, Scoring([onAxisPositiveNoise, backWall]).MeasureGapMm(line.Span));
        Assert.Equal(int.MaxValue, Scoring([onAxisPositiveNoise]).MeasureGapMm(line.Span));
    }

    private static DimLineContext Scoring(PlanWallAxes.Axis[] walls) => new(new View(), new DimensionReferenceCounter(), [], walls, new TraceIds());

    private static DimLine Line(double lengthMm) => new(XYZ.BasisX, XYZ.BasisY, 0, UnitManager.MmToFoot(lengthMm), 0, []);

    private static PlanWallAxes.Axis Wall(double startMm, double endMm, double depthMm) => new(
        new XYZ(UnitManager.MmToFoot(startMm), UnitManager.MmToFoot(depthMm), 0),
        XYZ.BasisX, UnitManager.MmToFoot(endMm - startMm), 0);
}
