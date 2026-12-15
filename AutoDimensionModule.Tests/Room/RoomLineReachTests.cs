using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RoomLineReachTests
{
    private const double MinHalf = 0.1;

    private static RoomLineCornerJoin.AxisSpan Line(double alongMin = 0, double alongMax = 10, double perpOffset = 0) =>
        new(new XYZ(1, 0, 0), new XYZ(0, 1, 0), alongMin, alongMax, perpOffset);

    private static PlanWallAxes.Axis VerticalAxis(
        double x, double halfWidth = 0, double y = -20, double length = 40, long hostId = 0) =>
        new(new XYZ(x, y, 0), new XYZ(0, 1, 0), length, halfWidth, hostId);

    private static PlanWallAxes.Axis ThickWall(double x, double halfWidth = 0.2, long hostId = 0) =>
        VerticalAxis(x, halfWidth, hostId: hostId);

    private static RoomLineReach.Reach MaxEndReach(
        RoomLineReach.ReachTargets targets,
        double maxReach = double.PositiveInfinity,
        double? wallMaxReach = null,
        BoundaryWeight weight = BoundaryWeight.RoomHole) =>
        RoomLineReach.FindEndTargets(Line(), weight, targets, Limits(maxReach, wallMaxReach ?? maxReach)).Max;

    private static RoomLineReach.Limits Limits(double maxReach, double wallMaxReach) => new(
        MinHalfWidth: MinHalf, MaxReach: maxReach, WallMaxReach: wallMaxReach,
        PastWall: 0.5, HalfSquare: 0.1, PerimeterHalfSquare: 0.1);

    [Fact]
    public void CloserWallBeatsFartherGrid()
    {
        RoomLineReach.ReachTargets targets = new([VerticalAxis(12, hostId: 41)], [ThickWall(11, hostId: 7)]);

        RoomLineReach.Reach reach = MaxEndReach(targets, maxReach: 3);

        Assert.Equal(1.0, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, reach.Target);
        Assert.Equal(7, reach.HostId);
    }

    [Fact]
    public void WallBeatsCloserGrid()
    {
        RoomLineReach.ReachTargets targets = new([VerticalAxis(11, hostId: 41)], [ThickWall(13, hostId: 7)]);

        RoomLineReach.Reach reach = MaxEndReach(targets, maxReach: 5);

        Assert.Equal(3.0, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, reach.Target);
        Assert.Equal(7, reach.HostId);
    }

    [Fact]
    public void EqualDistancePrefersWall()
    {
        RoomLineReach.ReachTargets targets = new([VerticalAxis(12, hostId: 41)], [ThickWall(12, hostId: 7)]);

        RoomLineReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(2.0, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, reach.Target);
        Assert.Equal(7, reach.HostId);
    }

    [Fact]
    public void WallAtMinWidthIsSkippedForFartherThickerWall()
    {
        RoomLineReach.ReachTargets targets = new([], [ThickWall(11, MinHalf, hostId: 7), ThickWall(12, hostId: 8)]);

        RoomLineReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(2.0, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, reach.Target);
        Assert.Equal(8, reach.HostId);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void AuxiliaryWallStopsAtNearFaceAndPreventsOppositeGridReach(bool atMinEnd, bool hasCrossingGrid)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [Room(1)]) { Weight = BoundaryWeight.RoomHole };
        var grids = new List<PlanWallAxes.Axis> { VerticalAxis(atMinEnd ? 11 : -1, hostId: 41) };
        if (hasCrossingGrid)
        {
            grids.Add(VerticalAxis(5, hostId: 42));
        }
        RoomLineReach.ReachTargets targets = new(
            grids,
            [ThickWall(atMinEnd ? -2 : 12, halfWidth: 0.4, hostId: 7) with { IsAuxiliary = true }]);

        (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(line, targets, Limits(12, 5));

        double margin = UnitManager.MmToFoot(DimensionThresholds.FaceMatchMm);
        Assert.Equal(atMinEnd ? -(1.6 + margin) : 0, moved.AlongMin, 6);
        Assert.Equal(atMinEnd ? 10 : 11.6 + margin, moved.AlongMax, 6);
        Assert.Contains(7L, hosts);
        Assert.DoesNotContain(41L, hosts);
        Assert.Equal(hasCrossingGrid, hosts.Contains(42L));
    }

    // Line along X on y=0 (0..10), PastWall = 0.5, WallMaxReach = 5; a wall along X sticks out past an end by `stick`.
    [Theory]
    [InlineData(0.3, true, 7L, 1.0, true, true)]
    [InlineData(0.3, false, 7L, 1.0, true, true)]
    [InlineData(0.7, true, 7L, 1.0, true, false)]
    [InlineData(0.3, true, 8L, 1.0, true, false)]
    [InlineData(0.3, true, 7L, 6.0, true, false)]
    [InlineData(0.3, true, 7L, 1.0, false, false)]
    public void OwnParallelWallEndWithinPastWallPullsLineToButt(double stick, bool atMax, long wallHost, double lateral, bool parallel, bool pulled)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [Room(1)]) { Weight = BoundaryWeight.Insulation, OwnBoundaryElementIds = [new ElementId(7L)] };
        PlanWallAxes.Axis wall = !parallel
            ? new(new XYZ(10 + stick, -5, 0), XYZ.BasisY, 10, 0.1, wallHost)
            : atMax
                ? new(new XYZ(2, lateral, 0), XYZ.BasisX, 8 + stick, 0.1, wallHost)
                : new(new XYZ(-stick, lateral, 0), XYZ.BasisX, 8 + stick, 0.1, wallHost);

        (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(line, new RoomLineReach.ReachTargets([], [wall]), Limits(12, 5));

        // A non-parallel wall is not a WallEnd candidate (and too thin for the old rule): the line stays.
        Assert.Equal(parallel && atMax && pulled ? 10 + stick : 10, moved.AlongMax, 6);
        Assert.Equal(parallel && !atMax && pulled ? -stick : 0, moved.AlongMin, 6);

        Assert.DoesNotContain(7L, hosts);
    }

    [Fact]
    public void WallEndRuleDoesNotOverrideExistingTarget()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [Room(1)]) { Weight = BoundaryWeight.Insulation, OwnBoundaryElementIds = [new ElementId(7L)] };
        var parallel = new PlanWallAxes.Axis(new XYZ(2, 1, 0), XYZ.BasisX, 8.3, 0.1, 7);

        (DimLine moved, _) = RoomLineReach.ExtendToTargets(line, new RoomLineReach.ReachTargets([], [parallel, ThickWall(11, hostId: 9)]), Limits(12, 5));

        Assert.Equal(11 + 0.5, moved.AlongMax, 6);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ColumnStopsAtNearFaceBeforeWall(bool atMinEnd)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [Room(1)]) { Weight = BoundaryWeight.RoomHole };
        var column = new ColumnCenter(7, new XYZ(atMinEnd ? -2 : 12, 0, 0), HalfX: 1, HalfY: 0.5);
        var targets = new RoomLineReach.ReachTargets(
            [VerticalAxis(atMinEnd ? 11 : -1, hostId: 41)],
            [ThickWall(atMinEnd ? -1.9 : 11.9, hostId: 8)],
            [column]);

        (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(line, targets, Limits(12, 5));

        double margin = UnitManager.MmToFoot(DimensionThresholds.FaceMatchMm);
        Assert.Equal(atMinEnd ? -1 - margin : 0, moved.AlongMin, 6);
        Assert.Equal(atMinEnd ? 10 : 11 + margin, moved.AlongMax, 6);
        Assert.Equal([7L], hosts);
    }

    [Fact]
    public void ColumnBesideRayDoesNotBlockWallReach()
    {
        var column = new ColumnCenter(7, new XYZ(11, 0.6, 0), HalfX: 0.4, HalfY: 0.5);
        var targets = new RoomLineReach.ReachTargets([], [ThickWall(12, hostId: 8)], [column]);

        RoomLineReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(RoomLineReach.ReachTarget.Wall, reach.Target);
        Assert.Equal(8, reach.HostId);
    }

    [Fact]
    public void EndInsideColumnBeyondItsAxisDoesNotExtendToWall()
    {
        var column = new ColumnCenter(7, new XYZ(9.8, 0, 0), HalfX: 0.4, HalfY: 0.5);
        var targets = new RoomLineReach.ReachTargets([], [ThickWall(12, hostId: 8)], [column]);

        RoomLineReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(RoomLineReach.ReachTarget.Column, reach.Target);
        Assert.Equal(0, reach.Distance);
        Assert.Equal(7, reach.HostId);
    }

    [Fact]
    public void AuxiliaryWallDoesNotPreventOppositeWallReach()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [Room(1)]) { Weight = BoundaryWeight.Brickwork };
        RoomLineReach.ReachTargets targets = new(
            [VerticalAxis(11, hostId: 41)],
            [ThickWall(-2, halfWidth: 0.4, hostId: 7) with { IsAuxiliary = true }, ThickWall(-3, hostId: 8), ThickWall(13, hostId: 9)]);

        (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(line, targets, Limits(12, 5));

        double margin = UnitManager.MmToFoot(DimensionThresholds.FaceMatchMm);
        Assert.Equal(-(1.6 + margin), moved.AlongMin, 6);
        Assert.Equal(13.5, moved.AlongMax, 6);
        Assert.Contains(7L, hosts);
        Assert.Contains(9L, hosts);
        Assert.DoesNotContain(8L, hosts);
    }

    [Fact]
    public void AuxiliaryWallStopsAtZeroWhenEndAlreadyInsideNearFace()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [Room(1)]) { Weight = BoundaryWeight.RoomHole };
        RoomLineReach.ReachTargets targets = new(
            [],
            [ThickWall(10.1, halfWidth: 0.4, hostId: 7) with { IsAuxiliary = true }]);

        (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(line, targets, Limits(12, 5));

        Assert.Equal(10.0, moved.AlongMax, 6);
        Assert.Equal([7L], hosts);
    }

    [Fact]
    public void WallWinsWhenGridIsPastMax()
    {
        RoomLineReach.ReachTargets targets = new([VerticalAxis(15)], [ThickWall(12)]);

        RoomLineReach.Reach reach = MaxEndReach(targets, maxReach: 3);

        Assert.Equal(2.0, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, reach.Target);
    }

    [Fact]
    public void WallUsedWhenNoGrid()
    {
        RoomLineReach.ReachTargets targets = new([], [ThickWall(12.4)]);

        RoomLineReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(2.4, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, reach.Target);
    }

    [Fact]
    public void EndCapWithinHalfWidthStillReachesAxis()
    {
        var endCap = VerticalAxis(x: 12, halfWidth: 0.3, y: 0.25, length: 10);

        RoomLineReach.Reach reach = MaxEndReach(new RoomLineReach.ReachTargets([], [endCap]));

        Assert.Equal(2.0, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, reach.Target);
    }

    [Fact]
    public void NoTargetsStays()
    {
        RoomLineReach.Reach reach = MaxEndReach(new RoomLineReach.ReachTargets([], []), maxReach: 3);

        Assert.Equal(0.0, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.None, reach.Target);
        Assert.Equal(0, reach.HostId);
    }

    [Fact]
    public void GridBehindMaxEndNotHit()
    {
        RoomLineReach.Reach reach = MaxEndReach(new RoomLineReach.ReachTargets([VerticalAxis(-3)], []));

        Assert.Equal(0.0, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.None, reach.Target);
    }

    [Fact]
    public void PerpOffsetLineMeasuresFromItsOwnRow()
    {
        RoomLineCornerJoin.AxisSpan line = Line(perpOffset: 2);

        RoomLineReach.Reach reach = RoomLineReach.FindEndTargets(
            line, BoundaryWeight.RoomHole, new RoomLineReach.ReachTargets([VerticalAxis(12)], []), Limits(double.PositiveInfinity, double.PositiveInfinity)).Max;

        Assert.Equal(2.0, reach.Distance, 6);
    }

    [Fact]
    public void EndsMoveOnlyForwardAndCanAdoptCrossingGrid()
    {
        (RoomLineReach.Reach min, RoomLineReach.Reach max) = RoomLineReach.FindEndTargets(
            Line(),
            BoundaryWeight.RoomHole,
            new RoomLineReach.ReachTargets([VerticalAxis(2), VerticalAxis(14)], []),
            Limits(double.PositiveInfinity, double.PositiveInfinity));

        Assert.Equal(0.0, min.Distance, 6);
        Assert.Equal(4.0, max.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.CrossingGrid, min.Target);
        Assert.Equal(RoomLineReach.ReachTarget.Grid, max.Target);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CloserCrossingGridKeepsEndAndAdoptsItsUniqueId(bool minEnd, bool vertical)
    {
        XYZ direction = vertical ? XYZ.BasisY : XYZ.BasisX;
        XYZ normal = vertical ? XYZ.BasisX : XYZ.BasisY;
        var line = new DimLine(direction, normal, 0, 10, 0, []) { Weight = BoundaryWeight.RoomHole };
        var inside = new PlanWallAxes.Axis(direction * (minEnd ? 1 : 9) - normal * 20, normal, 40, 0, 41);
        var outside = new PlanWallAxes.Axis(direction * (minEnd ? -4 : 14) - normal * 20, normal, 40, 0, 42);

        (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(
            line, new([inside, inside, outside], []), Limits(5, 5));
        DimLine adopted = moved.WithAdopted(hosts.Select(ElementIdHelper.Create), "reach");

        Assert.Equal(line, moved);
        Assert.Equal(new[] { 41L }, hosts);
        Assert.Equal(new[] { 41L }, adopted.BoundaryElementIds.Select(ElementIdHelper.GetRaw));
    }

    [Theory]
    [InlineData(8.0)]
    [InlineData(6.0)]
    public void EqualOrFartherCrossingGridKeepsForwardTarget(double insideX)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []) { Weight = BoundaryWeight.RoomHole };

        (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(
            line, new([VerticalAxis(insideX, hostId: 41), VerticalAxis(12, hostId: 42)], []),
            Limits(11, 11));

        Assert.Equal(0, moved.AlongMin);
        Assert.Equal(12, moved.AlongMax);
        // Связанный лимит: короткая линия принимает пересекающую Grid и на противоположном конце.
        Assert.Equal([41L, 42L], hosts);
    }

    [Fact]
    public void WallTargetStillBeatsCloserCrossingGrid()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []) { Weight = BoundaryWeight.RoomHole };

        (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(
            line,
            new([VerticalAxis(9, hostId: 41), VerticalAxis(14, hostId: 42)], [ThickWall(-1, hostId: 8), ThickWall(12, hostId: 7)]),
            Limits(5, 5));

        Assert.Equal(-1.5, moved.AlongMin);
        Assert.Equal(12.5, moved.AlongMax);
        Assert.Equal(new[] { 8L, 7L }, hosts);
    }

    [Fact]
    public void BothEndsAdoptSameCrossingGridOnce()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []) { Weight = BoundaryWeight.RoomHole };

        (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(
            line, new([VerticalAxis(5, hostId: 41), VerticalAxis(-6, hostId: 42), VerticalAxis(16, hostId: 43)], []),
            Limits(10, 5));

        Assert.Equal(line, moved);
        Assert.Equal(new[] { 41L }, hosts);
    }

    [Theory]
    [InlineData(0.0, 9.0, true)]
    [InlineData(20.0, 9.0, true)]
    [InlineData(0.0, 5.0, true)]
    [InlineData(0.0, 0.5, true)]
    [InlineData(0.0, 0.0, true)]
    [InlineData(0.0, -0.1, false)]
    public void CrossingGridWithoutForwardTargetIgnoresReachDistanceLimit(double forwardX, double insideX, bool expected)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []) { Weight = BoundaryWeight.RoomHole };
        var grids = new List<PlanWallAxes.Axis> { VerticalAxis(insideX, hostId: 41) };
        if (forwardX != 0)
        {
            grids.Add(VerticalAxis(forwardX, hostId: 42));
        }

        RoomLineReach.Reach reach = RoomLineReach.FindEndTargets(line.Span, line.Weight, new(grids, []), Limits(5, 5)).Max;

        Assert.Equal(0, reach.Distance);
        Assert.Equal(expected ? RoomLineReach.ReachTarget.CrossingGrid : RoomLineReach.ReachTarget.None, reach.Target);
        Assert.Equal(expected ? 41 : 0, reach.HostId);
    }

    [Theory]
    [InlineData(2999.0, true)]
    [InlineData(3000.0, false)]
    [InlineData(4000.0, false)]
    public void ForwardGridOnlyForLinesShorterThanLimit(double lengthMm, bool reaches)
    {
        double length = UnitManager.MmToFoot(lengthMm);

        RoomLineReach.Reach reach = RoomLineReach.FindEndTargets(
            Line(alongMax: length),
            BoundaryWeight.RoomHole,
            new([VerticalAxis(length + 2, hostId: 41)], []),
            RoomLineReach.Limits.FromThresholds()).Max;

        Assert.Equal(reaches ? RoomLineReach.ReachTarget.Grid : RoomLineReach.ReachTarget.None, reach.Target);
        Assert.Equal(reaches ? 2.0 : 0.0, reach.Distance, 6);
    }

    [Fact]
    public void LongLineKeepsEndsAndSkipsForwardGrid()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, UnitManager.MmToFoot(3500), 0, []) { Weight = BoundaryWeight.RoomHole };

        (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(
            line, new([VerticalAxis(line.AlongMax + 2, hostId: 41)], []), RoomLineReach.Limits.FromThresholds());

        Assert.Equal(line, moved);
        Assert.Empty(hosts);
    }

    [Fact]
    public void LongLineStillAdoptsCrossingGrid()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []) { Weight = BoundaryWeight.RoomHole };

        (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(
            line, new([VerticalAxis(5, hostId: 41)], []), Limits(5, 5));

        Assert.Equal(line, moved);
        Assert.Equal([41L], hosts);
    }

    [Fact]
    public void LongLineStillReachesWall()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, UnitManager.MmToFoot(3500), 0, []) { Weight = BoundaryWeight.RoomHole };

        (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(
            line, new([], [ThickWall(line.AlongMax + 1, hostId: 7)]), RoomLineReach.Limits.FromThresholds());

        Assert.Equal(line.AlongMax + 1.0 + UnitManager.MmToFoot(150), moved.AlongMax, 6);
        Assert.Equal([7L], hosts);
    }

    [Theory]
    [InlineData((int)BoundaryWeight.RoomHole, 3000.0, true)]
    [InlineData((int)BoundaryWeight.RoomHole, 3000.1, false)]
    [InlineData((int)BoundaryWeight.Brickwork, 1500.0, true)]
    [InlineData((int)BoundaryWeight.Brickwork, 1500.1, false)]
    [InlineData((int)BoundaryWeight.Insulation, 500.0, false)]
    [InlineData((int)BoundaryWeight.Auxiliary, 500.0, false)]
    [InlineData((int)BoundaryWeight.Invisible, 500.0, false)]
    public void ForwardGridRespectsWeightDistanceLimit(int weightValue, double distanceMm, bool reaches)
    {
        var weight = (BoundaryWeight)weightValue;
        double length = UnitManager.MmToFoot(1000);
        double gridX = length + UnitManager.MmToFoot(distanceMm);

        RoomLineReach.Reach reach = RoomLineReach.FindEndTargets(
            Line(alongMax: length),
            weight,
            new([VerticalAxis(gridX, hostId: 41)], []),
            RoomLineReach.Limits.FromThresholds()).Max;

        Assert.Equal(reaches ? RoomLineReach.ReachTarget.Grid : RoomLineReach.ReachTarget.None, reach.Target);
        Assert.Equal(reaches ? UnitManager.MmToFoot(distanceMm) : 0.0, reach.Distance, 6);
    }

    [Theory]
    [InlineData(2999.0, true)]
    [InlineData(3000.0, false)]
    public void ForwardGridForBrickworkStillRequiresLineShorterThanReachMaxMm(double lengthMm, bool reaches)
    {
        double length = UnitManager.MmToFoot(lengthMm);

        RoomLineReach.Reach reach = RoomLineReach.FindEndTargets(
            Line(alongMax: length),
            BoundaryWeight.Brickwork,
            new([VerticalAxis(length + UnitManager.MmToFoot(1000), hostId: 41)], []),
            RoomLineReach.Limits.FromThresholds()).Max;

        Assert.Equal(reaches ? RoomLineReach.ReachTarget.Grid : RoomLineReach.ReachTarget.None, reach.Target);
    }

    [Theory]
    [InlineData((int)BoundaryWeight.RoomHole, 3500.0)]
    [InlineData((int)BoundaryWeight.Brickwork, 2000.0)]
    public void ForwardGridLimitByWeightDoesNotExpandWithHigherReachMaxMm(int weightValue, double gridDistanceMm)
    {
        var weight = (BoundaryWeight)weightValue;
        double length = UnitManager.MmToFoot(2000);
        double gridDistance = UnitManager.MmToFoot(gridDistanceMm);

        RoomLineReach.Reach reach = RoomLineReach.FindEndTargets(
            Line(alongMax: length),
            weight,
            new([VerticalAxis(length + gridDistance, hostId: 41)], []),
            Limits(UnitManager.MmToFoot(5000), UnitManager.MmToFoot(1500))).Max;

        Assert.Equal(RoomLineReach.ReachTarget.None, reach.Target);
        Assert.Equal(0.0, reach.Distance, 6);
    }

    [Theory]
    [InlineData(2000.0, true)]
    [InlineData(3500.0, false)]
    public void GridAtEndpointFollowsLineLengthGate(double lengthMm, bool expectForwardGrid)
    {
        double length = UnitManager.MmToFoot(lengthMm);

        RoomLineReach.Reach reach = RoomLineReach.FindEndTargets(
            Line(alongMax: length),
            BoundaryWeight.RoomHole,
            new([VerticalAxis(length, hostId: 41)], []),
            RoomLineReach.Limits.FromThresholds()).Max;

        Assert.Equal(expectForwardGrid ? RoomLineReach.ReachTarget.Grid : RoomLineReach.ReachTarget.CrossingGrid, reach.Target);
        Assert.Equal(0.0, reach.Distance, 6);
        Assert.Equal(41, reach.HostId);
    }

    [Theory]
    [InlineData((int)BoundaryWeight.RoomHole, true, true)]
    [InlineData((int)BoundaryWeight.Brickwork, true, true)]
    [InlineData((int)BoundaryWeight.Insulation, true, true)]
    [InlineData((int)BoundaryWeight.Auxiliary, true, true)]
    [InlineData((int)BoundaryWeight.Invisible, true, false)]
    [InlineData((int)BoundaryWeight.Invisible, false, true)]
    public void CanExtendByWeightAndPerimeter(int weightValue, bool hasRooms, bool expected)
    {
        var rooms = hasRooms ? new[] { Room(1) } : Array.Empty<RoomRef>();
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, rooms) { Weight = (BoundaryWeight)weightValue };

        Assert.Equal(expected, RoomLineReach.CanExtend(line));
    }

    [Theory]
    [InlineData((int)BoundaryWeight.Insulation)]
    [InlineData((int)BoundaryWeight.Auxiliary)]
    public void NonGridWeightsStillReachWall(int weightValue)
    {
        var weight = (BoundaryWeight)weightValue;
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, UnitManager.MmToFoot(1000), 0, []) { Weight = weight };

        (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(
            line,
            new([VerticalAxis(line.AlongMax + UnitManager.MmToFoot(300), hostId: 41)], [ThickWall(line.AlongMax + UnitManager.MmToFoot(800), hostId: 7)]),
            RoomLineReach.Limits.FromThresholds());

        Assert.Equal(line.AlongMax + UnitManager.MmToFoot(800 + 150), moved.AlongMax, 6);
        Assert.Equal([7L], hosts);
    }

    [Theory]
    [InlineData((int)BoundaryWeight.RoomHole)]
    [InlineData((int)BoundaryWeight.Brickwork)]
    public void CrossingGridAdoptedForRoomHoleAndBrickworkOnLongLineWithoutDistanceCap(int weightValue)
    {
        var weight = (BoundaryWeight)weightValue;
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, UnitManager.MmToFoot(15000), 0, []) { Weight = weight };
        PlanWallAxes.Axis centerGrid = VerticalAxis(UnitManager.MmToFoot(7500), hostId: 41);

        (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(
            line, new([centerGrid], []), RoomLineReach.Limits.FromThresholds());

        Assert.Equal(line, moved);
        Assert.Equal([41L], hosts);
    }

    [Fact]
    public void CrossingGridAdoptsWhenForwardGridExceedsWeightLimit()
    {
        double length = UnitManager.MmToFoot(2500);
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, length, 0, []) { Weight = BoundaryWeight.Brickwork };
        // Forward grid at 2000 mm (> 1500 mm Brickwork cap -> not a valid forward target); crossing grid at 2200 mm from max end.
        PlanWallAxes.Axis forwardOutOfRange = VerticalAxis(length + UnitManager.MmToFoot(2000), hostId: 42);
        PlanWallAxes.Axis crossing = VerticalAxis(length - UnitManager.MmToFoot(2200), hostId: 41);

        RoomLineReach.Reach reach = RoomLineReach.FindEndTargets(
            line.Span, line.Weight, new([forwardOutOfRange, crossing], []), RoomLineReach.Limits.FromThresholds()).Max;

        Assert.Equal(RoomLineReach.ReachTarget.CrossingGrid, reach.Target);
        Assert.Equal(41, reach.HostId);
    }

    [Theory]
    [InlineData((int)BoundaryWeight.Insulation)]
    [InlineData((int)BoundaryWeight.Auxiliary)]
    [InlineData((int)BoundaryWeight.Invisible)]
    public void CrossingGridSkippedForOtherWeights(int weightValue)
    {
        var weight = (BoundaryWeight)weightValue;
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, UnitManager.MmToFoot(2000), 0, []) { Weight = weight };

        (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(
            line, new([VerticalAxis(UnitManager.MmToFoot(1000), hostId: 41)], []), RoomLineReach.Limits.FromThresholds());

        Assert.Equal(line, moved);
        Assert.Empty(hosts);
    }

    [Fact]
    public void InteriorGridDoesNotBlockEnds()
    {
        (RoomLineReach.Reach min, RoomLineReach.Reach max) = RoomLineReach.FindEndTargets(
            Line(),
            BoundaryWeight.RoomHole,
            new RoomLineReach.ReachTargets([VerticalAxis(5), VerticalAxis(-2), VerticalAxis(14)], []),
            Limits(double.PositiveInfinity, double.PositiveInfinity));

        Assert.Equal(2.0, min.Distance, 6);
        Assert.Equal(4.0, max.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Grid, min.Target);
        Assert.Equal(RoomLineReach.ReachTarget.Grid, max.Target);
    }

    [Fact]
    public void EqualGridsReachBothEnds()
    {
        (RoomLineReach.Reach min, RoomLineReach.Reach max) = RoomLineReach.FindEndTargets(
            Line(),
            BoundaryWeight.RoomHole,
            new RoomLineReach.ReachTargets([VerticalAxis(-2), VerticalAxis(12)], []),
            Limits(double.PositiveInfinity, double.PositiveInfinity));

        Assert.Equal(2.0, min.Distance, 6);
        Assert.Equal(2.0, max.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Grid, min.Target);
        Assert.Equal(RoomLineReach.ReachTarget.Grid, max.Target);
    }

    [Fact]
    public void UnequalGridsReachBothEnds()
    {
        (RoomLineReach.Reach min, RoomLineReach.Reach max) = RoomLineReach.FindEndTargets(
            Line(),
            BoundaryWeight.RoomHole,
            new RoomLineReach.ReachTargets([VerticalAxis(-4), VerticalAxis(12)], []),
            Limits(double.PositiveInfinity, double.PositiveInfinity));

        Assert.Equal(4.0, min.Distance, 6);
        Assert.Equal(2.0, max.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Grid, min.Target);
        Assert.Equal(RoomLineReach.ReachTarget.Grid, max.Target);
    }

    [Fact]
    public void WallOnOneEndKeepsOppositeGrid()
    {
        (RoomLineReach.Reach min, RoomLineReach.Reach max) = RoomLineReach.FindEndTargets(
            Line(),
            BoundaryWeight.RoomHole,
            new RoomLineReach.ReachTargets([VerticalAxis(11, hostId: 41)], [ThickWall(-1, hostId: 7)]),
            Limits(double.PositiveInfinity, double.PositiveInfinity));

        Assert.Equal(1.0, min.Distance, 6);
        Assert.Equal(1.0, max.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, min.Target);
        Assert.Equal(RoomLineReach.ReachTarget.Grid, max.Target);
    }

    [Fact]
    public void FartherWallKeepsNearerOppositeGrid()
    {
        (RoomLineReach.Reach min, RoomLineReach.Reach max) = RoomLineReach.FindEndTargets(
            Line(),
            BoundaryWeight.RoomHole,
            new RoomLineReach.ReachTargets([VerticalAxis(11, hostId: 41)], [ThickWall(-4, hostId: 7)]),
            Limits(double.PositiveInfinity, double.PositiveInfinity));

        Assert.Equal(4.0, min.Distance, 6);
        Assert.Equal(1.0, max.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, min.Target);
        Assert.Equal(7, min.HostId);
        Assert.Equal(RoomLineReach.ReachTarget.Grid, max.Target);
    }

    [Fact]
    public void BothWallsStay()
    {
        (RoomLineReach.Reach min, RoomLineReach.Reach max) = RoomLineReach.FindEndTargets(
            Line(),
            BoundaryWeight.RoomHole,
            new RoomLineReach.ReachTargets([], [ThickWall(-2, hostId: 7), ThickWall(14, hostId: 8)]),
            Limits(double.PositiveInfinity, double.PositiveInfinity));

        Assert.Equal(2.0, min.Distance, 6);
        Assert.Equal(4.0, max.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, min.Target);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, max.Target);
    }

    [Fact]
    public void SkewAxisIsNotPerpendicularTarget()
    {
        var skew = new PlanWallAxes.Axis(new XYZ(5, -20, 0), new XYZ(0.7071067811865476, 0.7071067811865476, 0), 40, 0);
        RoomLineReach.ReachTargets targets = new([skew], [skew]);

        RoomLineReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(0.0, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.None, reach.Target);
    }

    [Fact]
    public void ShortAxisMissingRayIsNotHit()
    {
        var shortAxis = new PlanWallAxes.Axis(new XYZ(12, 5, 0), new XYZ(0, 1, 0), 3, 0);

        RoomLineReach.Reach reach = MaxEndReach(new RoomLineReach.ReachTargets([shortAxis], []));

        Assert.Equal(0.0, reach.Distance, 6);
    }

    [Fact]
    public void WallPastMaxReachesGridWithinMax()
    {
        double reach = MaxEndReach(new([VerticalAxis(12)], [ThickWall(20)]), maxReach: 12, wallMaxReach: 5).Distance;

        Assert.Equal(2.0, reach, 6);
    }

    [Fact]
    public void WallAndGridPastMaxExtendEnd()
    {
        double reach = MaxEndReach(new([VerticalAxis(14)], [ThickWall(20)]), maxReach: 3).Distance;

        Assert.Equal(0.0, reach, 6);
    }

    [Fact]
    public void EndAlreadyOnWallStays()
    {
        RoomLineReach.Reach reach = MaxEndReach(
            new([VerticalAxis(11, hostId: 41)], [ThickWall(10, hostId: 7)]),
            maxReach: 5);

        Assert.Equal(0.0, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, reach.Target);
        Assert.Equal(7, reach.HostId);
    }

    [Fact]
    public void WallBeyondOwnCapFallsThroughToGrid()
    {
        RoomLineReach.Reach reach = MaxEndReach(
            new([VerticalAxis(13, hostId: 41)], [ThickWall(12, hostId: 7)]),
            maxReach: 12,
            wallMaxReach: 1);

        Assert.Equal(3.0, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Grid, reach.Target);
        Assert.Equal(41, reach.HostId);
    }

    [Fact]
    public void WallWithinCapStopsAtAxis()
    {
        RoomLineReach.Reach reach = MaxEndReach(
            new([VerticalAxis(14, hostId: 9)], [ThickWall(12, hostId: 7)]),
            maxReach: 5);

        Assert.Equal(2.0, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, reach.Target);
        Assert.Equal(7, reach.HostId);
    }

    [Fact]
    public void ThinWallFallsThroughToGrid()
    {
        double reach = MaxEndReach(new([VerticalAxis(13)], [VerticalAxis(11, halfWidth: 0.05)]), maxReach: 12).Distance;

        Assert.Equal(3.0, reach, 6);
    }

    [Fact]
    public void BothEndSquaresIgnoreGrids()
    {
        double half = UnitManager.MmToFoot(75);
        var hosts = new List<long>();
        RoomLineReach.AppendEndHosts(
            new XYZ(0, 0, 0),
            new XYZ(10, 0, 0),
            half,
            new RoomLineReach.ReachTargets(
                [VerticalAxis(0, hostId: 41), VerticalAxis(10.1, hostId: 42)],
                [ThickWall(10, hostId: 7)]),
            MinHalf,
            hosts);

        Assert.Equal([7L], hosts);
    }

    [Fact]
    public void ReachToWallDoesNotAdoptNearbyGrid()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []) { Weight = BoundaryWeight.Brickwork };
        RoomLineReach.Limits limits = Limits(12, 5) with { HalfSquare = UnitManager.MmToFoot(75) };

        (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(
            line, new([VerticalAxis(12.1, hostId: 41)], [ThickWall(12, hostId: 7)]), limits);

        Assert.Equal(12 + limits.PastWall, moved.AlongMax, 6);

        Assert.Equal([7L], hosts);
    }

    [Fact]
    public void SquareSkipsThinWallAndDistantAxis()
    {
        double half = UnitManager.MmToFoot(75);
        var hosts = new List<long>();
        RoomLineReach.AppendEndHosts(
            new XYZ(10, 0, 0),
            new XYZ(10, 0, 0),
            half,
            new RoomLineReach.ReachTargets(
                [VerticalAxis(15, hostId: 41)],
                [VerticalAxis(10, halfWidth: 0.05, hostId: 7)]),
            MinHalf,
            hosts);

        Assert.Empty(hosts);
    }

    [Fact]
    public void SquareReachesEndCapOfChosenWall()
    {
        double half = UnitManager.MmToFoot(75);
        PlanWallAxes.Axis endCap = VerticalAxis(x: 12, halfWidth: 0.3, y: 0.25, length: 10, hostId: 7);
        var hosts = new List<long>();
        XYZ end = new(12, 0, 0);
        RoomLineReach.AppendEndHosts(end, end, half, new([], [endCap]), MinHalf, hosts);

        Assert.Equal([7L], hosts);
    }

    [Fact]
    public void AppendEndHostsIgnoresWallAtExactMinWidth()
    {
        double half = UnitManager.MmToFoot(75);
        PlanWallAxes.Axis exactMin = VerticalAxis(x: 10, halfWidth: MinHalf, hostId: 7);
        PlanWallAxes.Axis justAbove = VerticalAxis(x: 10, halfWidth: MinHalf + 0.01, hostId: 8);
        var hosts = new List<long>();
        XYZ end = new(10, 0, 0);
        RoomLineReach.AppendEndHosts(end, end, half, new([], [exactMin, justAbove]), MinHalf, hosts);

        Assert.Equal([8L], hosts);
    }

    [Theory]
    [InlineData(29.9, false)]
    [InlineData(30.0, false)]
    [InlineData(30.1, true)]
    [InlineData(40.0, true)]
    [InlineData(50.0, true)]
    public void ResolveCollectsCrossingWallsAboveThirtyMillimetres(double widthMm, bool expected)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []);
        PlanWallAxes.Axis wall = VerticalAxis(5, UnitManager.MmToFoot(widthMm) / 2, hostId: 9);

        (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(
            line, new([], [wall, wall]), RoomLineReach.Limits.FromThresholds());
        DimLine adopted = moved.WithAdopted(hosts.Select(ElementIdHelper.Create), "reach");

        Assert.Equal(line.AlongMin, moved.AlongMin);
        Assert.Equal(line.AlongMax, moved.AlongMax);
        Assert.Equal(expected ? new[] { 9L } : [], hosts);
        Assert.Equal(expected ? 1 : 0, adopted.BoundaryElementIds.Count);
    }

    [Theory]
    [InlineData(20.0)]
    [InlineData(29.9)]
    [InlineData(30.0)]
    public void WallAtOrBelowMinWidthDoesNotExtendEnds(double widthMm)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []);
        PlanWallAxes.Axis wall = VerticalAxis(12, UnitManager.MmToFoot(widthMm) / 2, hostId: 9);

        (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(
            line, new([], [wall]), RoomLineReach.Limits.FromThresholds());

        Assert.Equal(line, moved);
        Assert.Empty(hosts);
    }

    [Fact]
    public void WallJustAboveMinWidthExtendsEnd()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []);
        PlanWallAxes.Axis wall = VerticalAxis(12, UnitManager.MmToFoot(30.1) / 2, hostId: 9);

        (DimLine moved, List<long> hosts) = RoomLineReach.ExtendToTargets(
            line, new([], [wall]), RoomLineReach.Limits.FromThresholds());

        Assert.Equal(line.AlongMax + 2.0 + UnitManager.MmToFoot(150), moved.AlongMax, 6);
        Assert.Equal([9L], hosts);
    }

    [Fact]
    public void CrossingWallOnSpanIsCollected()
    {
        var hosts = new List<long>();
        RoomLineReach.AppendCrossingWallHosts(Line(), [ThickWall(5, hostId: 7), ThickWall(0, hostId: 8)], MinHalf, hosts);

        Assert.Equal([7L, 8L], hosts);
    }

    [Fact]
    public void CrossingSkipsWallAtMinWidthAndTakesThickerWallAtFarEnd()
    {
        var hosts = new List<long>();
        RoomLineReach.AppendCrossingWallHosts(
            Line(),
            [VerticalAxis(10, halfWidth: MinHalf, hostId: 9), VerticalAxis(10, halfWidth: MinHalf + 0.01, hostId: 10)],
            MinHalf,
            hosts);

        Assert.Equal([10L], hosts);
    }

    [Fact]
    public void CrossingSkipsThinParallelAndOutside()
    {
        var hosts = new List<long>();
        RoomLineReach.AppendCrossingWallHosts(
            Line(),
            [
                VerticalAxis(5, halfWidth: 0.05, hostId: 1),
                new PlanWallAxes.Axis(new XYZ(-10, 0, 0), new XYZ(1, 0, 0), 40, 0.2, 2),
                ThickWall(15, hostId: 3),
            ],
            MinHalf,
            hosts);

        Assert.Empty(hosts);
    }

    private static DimLine ReachLine(RoomRef own, double perp = 0) => new(new XYZ(1, 0, 0), new XYZ(0, 1, 0), 0, 10, perp, [own]);

    private static RoomRef Room(int id) => new(new ElementId(id), 10);

    private static RoomOutline Box(RoomRef room, double x0, double x1, double y0 = -5, double y1 = 5) =>
        new(room, [new XYZ(x0, y0, 0), new XYZ(x1, y0, 0), new XYZ(x1, y1, 0), new XYZ(x0, y1, 0)]);

    private static long[] Ids(IEnumerable<RoomRef> rooms) => [.. rooms.Select(static room => ElementIdHelper.GetRaw(room.Id))];

    [Fact]
    public void TailMiddleInsideAnotherRoomIsEnteredNotOwned()
    {
        RoomRef own = Room(1);
        RoomRef other = Room(2);
        DimLine line = ReachLine(own);

        (DimLine result, IReadOnlyList<RoomRef> entered) = RoomLineReach.WithEnteredRooms(
            line, line with { AlongMax = 14 }, [Box(own, -1, 11), Box(other, 11, 20)]);

        Assert.Equal([1L], Ids(result.Rooms));
        Assert.Equal([2L], Ids(result.EnteredRooms));
        Assert.Equal([2L], Ids(entered));
    }

    [Fact]
    public void RoomTouchedOnlyAtTheEndIsNotEntered()
    {
        RoomRef own = Room(1);
        DimLine line = ReachLine(own);

        (DimLine result, IReadOnlyList<RoomRef> entered) = RoomLineReach.WithEnteredRooms(
            line, line with { AlongMax = 14 }, [Box(own, -1, 11), Box(Room(2), 13, 20)]);

        Assert.Empty(result.EnteredRooms);
        Assert.Empty(entered);
    }

    [Fact]
    public void TailOutsideRoomsContributesToAreaOnlyWhileRetained()
    {
        RoomRef own = Room(1);
        DimLine line = ReachLine(own);
        (DimLine result, _) = RoomLineReach.WithEnteredRooms(
            line, line with { AlongMax = 14 }, [Box(own, -1, 11), Box(Room(2), 13, 20)]);

        Assert.Equal(0, result.WithScore([], 0).Score!.Value.Area, 9);
        Assert.Equal(-1, (result with { AlongMax = 10 }).WithScore([], 0).Score!.Value.Area, 9);
    }

    [Fact]
    public void TailInsideOwnRoomDoesNotAddRoomlessArea()
    {
        RoomRef own = Room(1);
        DimLine line = ReachLine(own);
        (DimLine result, _) = RoomLineReach.WithEnteredRooms(line, line with { AlongMax = 14 }, [Box(own, -1, 20)]);

        Assert.Equal(-1, result.WithScore([], 0).Score!.Value.Area, 9);
    }

    [Fact]
    public void LineWithoutTailKeepsItself()
    {
        DimLine line = ReachLine(Room(1));

        (DimLine result, IReadOnlyList<RoomRef> entered) = RoomLineReach.WithEnteredRooms(line, line, [Box(Room(2), -1, 20)]);

        Assert.Same(line, result);
        Assert.Empty(entered);
    }

    [Fact]
    public void PerimeterLineEntersNoRooms()
    {
        DimLine perimeter = ReachLine(Room(1)) with { Rooms = [] };
        DimLine moved = perimeter with { AlongMax = 14 };

        (DimLine result, IReadOnlyList<RoomRef> entered) = RoomLineReach.WithEnteredRooms(perimeter, moved, [Box(Room(2), -1, 20)]);

        Assert.Same(moved, result);
        Assert.Empty(entered);
    }

    [Fact]
    public void MinTailAndMaxTailEachFindTheirRoom()
    {
        DimLine line = ReachLine(Room(1));

        (DimLine result, _) = RoomLineReach.WithEnteredRooms(
            line, line with { AlongMin = -4, AlongMax = 14 }, [Box(Room(2), -20, -1), Box(Room(3), 11, 20)]);

        Assert.Equal([2L, 3L], Ids(result.EnteredRooms));
    }

    [Fact]
    public void RoomEnteredByBothTailsIsAddedOnce()
    {
        DimLine line = ReachLine(Room(1));

        (DimLine result, IReadOnlyList<RoomRef> entered) = RoomLineReach.WithEnteredRooms(
            line, line with { AlongMin = -4, AlongMax = 14 }, [Box(Room(2), -20, 20)]);

        Assert.Equal([2L], Ids(result.EnteredRooms));
        Assert.Equal([2L], Ids(entered));
    }

    [Fact]
    public void OwnRoomOutlineIsSkipped()
    {
        RoomRef own = Room(1);
        DimLine line = ReachLine(own);

        (DimLine result, IReadOnlyList<RoomRef> entered) = RoomLineReach.WithEnteredRooms(line, line with { AlongMax = 14 }, [Box(own, -1, 20)]);

        Assert.Empty(result.EnteredRooms);
        Assert.Empty(entered);
    }

    [Theory]
    [InlineData(2, 4, true)]
    [InlineData(-1, 1, false)]
    public void ProbePointFollowsPerpOffset(double y0, double y1, bool expected)
    {
        DimLine line = ReachLine(Room(1), perp: 3);

        (_, IReadOnlyList<RoomRef> entered) = RoomLineReach.WithEnteredRooms(line, line with { AlongMax = 14 }, [Box(Room(2), 11, 20, y0, y1)]);

        Assert.Equal(expected, entered.Count == 1);
    }
}
