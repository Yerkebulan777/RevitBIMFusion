using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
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
        Assert.Equal(3000, line.WithWallAxisGap(walls).WallAxisGapMm);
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
    [InlineData(false, 0.9829722808)]
    [InlineData(true, 0.0950516635)]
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
        Assert.Equal(1100, source.WithWallAxisGap([wall]).ScoreGapMm);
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
    public void NeighborDimensionChangesTheActualRoomOffset()
    {
        RoomRef room = new(new ElementId(1), 250, XYZ.Zero);
        DimLine source = Line(3000) with { TraceId = 1, Rooms = [room] };
        DimLine other = source with { TraceId = 2, PerpOffset = UnitManager.MmToFoot(1000) };
        PlanWallAxes.Axis[] walls = [Wall(0, 3000, 6000)];

        DimLine alone = Assert.Single(RoomOffsetLineBuilder.ApplyOffset([source], walls));
        DimLine beside = RoomOffsetLineBuilder.ApplyOffset([source, other], walls)[0];

        Assert.Equal(400, UnitManager.FootToWholeMm(alone.PerpOffset));
        Assert.Equal(250, UnitManager.FootToWholeMm(beside.PerpOffset));
        Assert.Equal(1100, beside.WallAxisGapMm);
    }

    [Fact]
    public void CappedDepthIsMeasuredAgainAtTheCandidateAxis()
    {
        DimLine source = Line(4000) with { TraceId = 1 };
        PlanWallAxes.Axis[] walls = [Wall(0, 2000, 2000), Wall(2000, 4000, 20000)];

        Assert.Equal(6000, PlanWallAxes.MeasureShiftDepthMm(source, walls, []));
        Assert.Equal(5750, PlanWallAxes.MeasureShiftDepthMm(source, walls, [], shiftMm: 500));
    }

    [Fact]
    public void NegativeShiftMeasuresTowardTheNeighborBehindTheOriginalNormal()
    {
        DimLine source = Line(3000) with { TraceId = 1, PerpOffset = UnitManager.MmToFoot(1500) };
        DimLine other = source with { TraceId = 2, PerpOffset = UnitManager.MmToFoot(500) };
        PlanWallAxes.Axis[] walls = [Wall(0, 3000, 6500)];

        Assert.Equal(5000, PlanWallAxes.MeasureShiftDepthMm(source, walls, [source, other]));
        Assert.Equal(200, PlanWallAxes.MeasureShiftDepthMm(source, walls, [source, other], shiftMm: -800));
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
        Assert.Equal(0.5, context.CalculateMergeScoreUpperBound(source).Proportion, 9);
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

    private static DimLine Line(double lengthMm) => new(XYZ.BasisX, XYZ.BasisY, 0, UnitManager.MmToFoot(lengthMm), 0, []);

    private static PlanWallAxes.Axis Wall(double startMm, double endMm, double depthMm) => new(
        new XYZ(UnitManager.MmToFoot(startMm), UnitManager.MmToFoot(depthMm), 0),
        XYZ.BasisX, UnitManager.MmToFoot(endMm - startMm), 0);
}
