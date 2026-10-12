using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

// Правила дотяга конца.
// Линия — вдоль X, интервал [0, 10]; Max-конец — x = 10, луч +X, Min-конец — −X.
// Стена не тоньше MinHalf (полутолщина ≥ 0.1). Расстояние — до оси.
// Стена в своём пределе закрывает ось Grid. Стена с любой стороны гасит Grid другого конца.
// Две оси Grid — ближайший конец; равная дальность — AlongMin. Нет цели — конец стоит.
public class PlanWallAxesTests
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
        RoomLineReach.HoleTargets targets,
        double maxReach = double.PositiveInfinity,
        double? wallMaxReach = null) =>
        RoomLineReach.ResolveEnds(Line(), targets, MinHalf, maxReach, wallMaxReach ?? maxReach).Max;

    [Fact]
    public void CloserWallBeatsFartherGrid()
    {
        // Ось стены на 1, ось Grid на 2. Стена ближе, конец встаёт на ось.
        RoomLineReach.HoleTargets targets = new([VerticalAxis(12, hostId: 41)], [ThickWall(11, hostId: 7)]);

        RoomLineReach.Reach reach = MaxEndReach(targets, maxReach: 3);

        Assert.Equal(1.0, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, reach.Target);
        Assert.Equal(7, reach.HostId);
    }

    [Fact]
    public void WallBeatsCloserGrid()
    {
        RoomLineReach.HoleTargets targets = new([VerticalAxis(11, hostId: 41)], [ThickWall(13, hostId: 7)]);

        RoomLineReach.Reach reach = MaxEndReach(targets, maxReach: 5);

        Assert.Equal(3.0, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, reach.Target);
        Assert.Equal(7, reach.HostId);
    }

    [Fact]
    public void EqualDistancePrefersWall()
    {
        RoomLineReach.HoleTargets targets = new([VerticalAxis(12, hostId: 41)], [ThickWall(12, hostId: 7)]);

        RoomLineReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(2.0, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, reach.Target);
        Assert.Equal(7, reach.HostId);
    }

    [Fact]
    public void WallAtMinWidthIsATarget()
    {
        RoomLineReach.HoleTargets targets = new([], [ThickWall(12, halfWidth: MinHalf)]);

        RoomLineReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(2.0, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, reach.Target);
    }

    [Fact]
    public void WallWinsWhenGridIsPastMax()
    {
        RoomLineReach.HoleTargets targets = new([VerticalAxis(15)], [ThickWall(12)]);

        RoomLineReach.Reach reach = MaxEndReach(targets, maxReach: 3);

        Assert.Equal(2.0, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, reach.Target);
    }

    [Fact]
    public void WallUsedWhenNoGrid()
    {
        // Ось на 12.4: до оси 2.4, дальше конец не идёт.
        RoomLineReach.HoleTargets targets = new([], [ThickWall(12.4)]);

        RoomLineReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(2.4, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, reach.Target);
    }

    [Fact]
    public void EndCapWithinHalfWidthStillReachesAxis()
    {
        // Отрезок оси начинается на y = 0.25, луч идёт по y = 0. Торц в пределах полутолщины 0.3.
        var endCap = VerticalAxis(x: 12, halfWidth: 0.3, y: 0.25, length: 10);

        RoomLineReach.Reach reach = MaxEndReach(new RoomLineReach.HoleTargets([], [endCap]));

        Assert.Equal(2.0, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, reach.Target);
    }

    [Fact]
    public void NoTargetsStays()
    {
        RoomLineReach.Reach reach = MaxEndReach(new RoomLineReach.HoleTargets([], []), maxReach: 3);

        Assert.Equal(0.0, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.None, reach.Target);
        Assert.Equal(0, reach.HostId);
    }

    [Fact]
    public void GridBehindMaxEndNotHit()
    {
        RoomLineReach.Reach reach = MaxEndReach(new RoomLineReach.HoleTargets([VerticalAxis(-3)], []));

        Assert.Equal(0.0, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.None, reach.Target);
    }

    [Fact]
    public void PerpOffsetLineMeasuresFromItsOwnRow()
    {
        RoomLineCornerJoin.AxisSpan line = Line(perpOffset: 2);

        RoomLineReach.Reach reach = RoomLineReach.ResolveEnds(
            line, new RoomLineReach.HoleTargets([VerticalAxis(12)], []), MinHalf, maxReach: double.PositiveInfinity, wallMaxReach: double.PositiveInfinity).Max;

        Assert.Equal(2.0, reach.Distance, 6);
    }

    [Fact]
    public void EndsReachOnlyTargetsAhead()
    {
        // Ось на x = 2 позади Max и не по лучу Min. Max дотягивается к оси на x = 14.
        (RoomLineReach.Reach min, RoomLineReach.Reach max) = RoomLineReach.ResolveEnds(
            Line(),
            new RoomLineReach.HoleTargets([VerticalAxis(2), VerticalAxis(14)], []),
            MinHalf,
            maxReach: double.PositiveInfinity,
            wallMaxReach: double.PositiveInfinity);

        Assert.Equal(0.0, min.Distance, 6);
        Assert.Equal(4.0, max.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.None, min.Target);
        Assert.Equal(RoomLineReach.ReachTarget.Grid, max.Target);
    }

    [Fact]
    public void InteriorGridDoesNotBlockEnds()
    {
        (RoomLineReach.Reach min, RoomLineReach.Reach max) = RoomLineReach.ResolveEnds(
            Line(),
            new RoomLineReach.HoleTargets([VerticalAxis(5), VerticalAxis(-2), VerticalAxis(14)], []),
            MinHalf,
            maxReach: double.PositiveInfinity,
            wallMaxReach: double.PositiveInfinity);

        Assert.Equal(2.0, min.Distance, 6);
        Assert.Equal(0.0, max.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Grid, min.Target);
        Assert.Equal(RoomLineReach.ReachTarget.None, max.Target);
    }

    [Fact]
    public void EqualGridKeepsMinEnd()
    {
        (RoomLineReach.Reach min, RoomLineReach.Reach max) = RoomLineReach.ResolveEnds(
            Line(),
            new RoomLineReach.HoleTargets([VerticalAxis(-2), VerticalAxis(12)], []),
            MinHalf,
            maxReach: double.PositiveInfinity,
            wallMaxReach: double.PositiveInfinity);

        Assert.Equal(2.0, min.Distance, 6);
        Assert.Equal(0.0, max.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Grid, min.Target);
        Assert.Equal(RoomLineReach.ReachTarget.None, max.Target);
    }

    [Fact]
    public void NearerGridEndWins()
    {
        (RoomLineReach.Reach min, RoomLineReach.Reach max) = RoomLineReach.ResolveEnds(
            Line(),
            new RoomLineReach.HoleTargets([VerticalAxis(-4), VerticalAxis(12)], []),
            MinHalf,
            maxReach: double.PositiveInfinity,
            wallMaxReach: double.PositiveInfinity);

        Assert.Equal(0.0, min.Distance, 6);
        Assert.Equal(2.0, max.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.None, min.Target);
        Assert.Equal(RoomLineReach.ReachTarget.Grid, max.Target);
    }

    [Fact]
    public void WallOnEitherEndDropsOppositeGrid()
    {
        (RoomLineReach.Reach min, RoomLineReach.Reach max) = RoomLineReach.ResolveEnds(
            Line(),
            new RoomLineReach.HoleTargets([VerticalAxis(11, hostId: 41)], [ThickWall(-1, hostId: 7)]),
            MinHalf,
            maxReach: 5,
            wallMaxReach: 5);

        Assert.Equal(1.0, min.Distance, 6);
        Assert.Equal(0.0, max.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, min.Target);
        Assert.Equal(RoomLineReach.ReachTarget.None, max.Target);
    }

    [Fact]
    public void FartherWallBeatsNearerOppositeGrid()
    {
        (RoomLineReach.Reach min, RoomLineReach.Reach max) = RoomLineReach.ResolveEnds(
            Line(),
            new RoomLineReach.HoleTargets([VerticalAxis(11, hostId: 41)], [ThickWall(-4, hostId: 7)]),
            MinHalf,
            maxReach: 5,
            wallMaxReach: 5);

        Assert.Equal(4.0, min.Distance, 6);
        Assert.Equal(0.0, max.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, min.Target);
        Assert.Equal(7, min.HostId);
        Assert.Equal(RoomLineReach.ReachTarget.None, max.Target);
    }

    [Fact]
    public void BothWallsStay()
    {
        (RoomLineReach.Reach min, RoomLineReach.Reach max) = RoomLineReach.ResolveEnds(
            Line(),
            new RoomLineReach.HoleTargets([], [ThickWall(-2, hostId: 7), ThickWall(14, hostId: 8)]),
            MinHalf,
            maxReach: double.PositiveInfinity,
            wallMaxReach: double.PositiveInfinity);

        Assert.Equal(2.0, min.Distance, 6);
        Assert.Equal(4.0, max.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, min.Target);
        Assert.Equal(RoomLineReach.ReachTarget.Wall, max.Target);
    }

    [Fact]
    public void SkewAxisIsNotPerpendicularTarget()
    {
        var skew = new PlanWallAxes.Axis(new XYZ(5, -20, 0), new XYZ(0.7071067811865476, 0.7071067811865476, 0), 40, 0);
        RoomLineReach.HoleTargets targets = new([skew], [skew]);

        RoomLineReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(0.0, reach.Distance, 6);
        Assert.Equal(RoomLineReach.ReachTarget.None, reach.Target);
    }

    [Fact]
    public void ShortAxisMissingRayIsNotHit()
    {
        var shortAxis = new PlanWallAxes.Axis(new XYZ(12, 5, 0), new XYZ(0, 1, 0), 3, 0);

        RoomLineReach.Reach reach = MaxEndReach(new RoomLineReach.HoleTargets([shortAxis], []));

        Assert.Equal(0.0, reach.Distance, 6);
    }

    [Fact]
    public void AxisHitKeepsNearerWall()
    {
        double? distance = PlanWallAxes.NearestAxisHit(
            Line(),
            5,
            new XYZ(0, 1, 0),
            [HorizontalWall(10), HorizontalWall(4)]);

        Assert.Equal(4.0, distance.GetValueOrDefault(), 6);
    }

    [Fact]
    public void AxisGapMmRoundsToWholeMillimeters()
    {
        int gapMm = PlanWallAxes.AxisGapMm(Line(), [HorizontalWall(6, halfWidth: 1)]);

        Assert.Equal(1829, gapMm);
    }

    // Стену позади оси луч не видит: зазор новой оси склейки смотрит только вперёд.
    [Fact]
    public void AxisGapMmIgnoresWallBehindAxis()
    {
        int gapMm = PlanWallAxes.AxisGapMm(Line(perpOffset: 3), [HorizontalWall(2), HorizontalWall(6)]);

        Assert.Equal(914, gapMm);
    }

    [Fact]
    public void AxisGapMmTakesMinimumInteriorStation()
    {
        // 2500 мм → 3 равные части (~833 мм). Ближняя стена на дальнем стыке.
        // Стена на отметке 1000 мм от начала в пробу не попадает.
        double lengthFt = UnitManager.MmToFoot(2500);
        double joint = lengthFt * 2.0 / 3.0;
        PlanWallAxes.Axis far = new(new XYZ(-1, 6, 0), new XYZ(1, 0, 0), lengthFt + 2, 0);
        PlanWallAxes.Axis atJoint = new(new XYZ(joint - 0.15, 2, 0), new XYZ(1, 0, 0), 0.3, 0);
        PlanWallAxes.Axis atFixedStep = new(new XYZ(UnitManager.MmToFoot(1000) - 0.05, 1, 0), new XYZ(1, 0, 0), 0.1, 0);

        int gapMm = PlanWallAxes.AxisGapMm(Line(alongMax: lengthFt), [far, atJoint, atFixedStep]);

        Assert.Equal(610, gapMm);
    }

    [Fact]
    public void AxisGapMmIgnoresEndpoints()
    {
        PlanWallAxes.Axis atStart = new(new XYZ(-0.2, 1, 0), new XYZ(1, 0, 0), 0.5, 0);

        int gapMm = PlanWallAxes.AxisGapMm(Line(), [atStart, HorizontalWall(6)]);

        Assert.Equal(1829, gapMm);
    }

    [Fact]
    public void AxisGapMmOnShortLineUsesMiddle()
    {
        // 6 футов ≈ 1829 мм → две части, единственный стык в середине. Стена у конца не пробуется.
        PlanWallAxes.Axis atMiddle = new(new XYZ(-1, 6, 0), new XYZ(1, 0, 0), 5, 0);
        PlanWallAxes.Axis atStep = new(new XYZ(4.5, 2, 0), new XYZ(1, 0, 0), 2, 0);

        int gapMm = PlanWallAxes.AxisGapMm(Line(alongMax: 6), [atMiddle, atStep]);

        Assert.Equal(1829, gapMm);
    }

    [Fact]
    public void AxisGapMmIsMaxWhenNoWall()
    {
        int gapMm = PlanWallAxes.AxisGapMm(Line(), []);

        Assert.Equal(int.MaxValue, gapMm);
    }

    // Линия y = 0, нормаль +Y. Вперёд — грань на 1,5 футах (457 мм), назад — на 3,5 футах (1067 мм). Среднее сторон.
    [Fact]
    public void FaceGapMmAveragesBothSidesToNearFace()
    {
        int gapMm = PlanWallAxes.FaceGapMm(Line(), [HorizontalWall(2, halfWidth: 0.5), HorizontalWall(-4, halfWidth: 0.5)]);

        Assert.Equal(762, gapMm);
    }

    // 10 футов ≈ 3048 мм → три части, пробы в серединах. Простенок перед средней пробой — минимум стороны: (305 + 5000) / 2.
    [Fact]
    public void FaceGapMmTakesMinimumProbePerSide()
    {
        PlanWallAxes.Axis pier = new(new XYZ(4.5, 1, 0), new XYZ(1, 0, 0), 1, 0);

        int gapMm = PlanWallAxes.FaceGapMm(Line(), [HorizontalWall(6), pier]);

        Assert.Equal(2652, gapMm);
    }

    [Fact]
    public void FaceGapMmCountsMissAndFarWallAsCap()
    {
        Assert.Equal(DimLineScore.MissingFaceGapMm, PlanWallAxes.FaceGapMm(Line(), []));
        Assert.Equal(DimLineScore.MissingFaceGapMm, PlanWallAxes.FaceGapMm(Line(), [HorizontalWall(30), HorizontalWall(-30)]));
        Assert.Equal(2805, PlanWallAxes.FaceGapMm(Line(), [HorizontalWall(2)]));
    }

    [Fact]
    public void WallPastMaxReachesGridWithinMax()
    {
        double reach = MaxEndReach(new([VerticalAxis(12)], [ThickWall(20)]), maxReach: 5).Distance;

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
            maxReach: 5,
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
        double reach = MaxEndReach(new([VerticalAxis(13)], [VerticalAxis(11, halfWidth: 0.05)]), maxReach: 4).Distance;

        Assert.Equal(3.0, reach, 6);
    }

    [Fact]
    public void BothEndsWriteWallBeforeGrid()
    {
        double half = UnitManager.MmToFoot(75);
        var hosts = new List<long>();
        RoomLineReach.AppendEndHosts(
            new XYZ(0, 0, 0),
            new XYZ(10, 0, 0),
            half,
            new RoomLineReach.HoleTargets(
                [VerticalAxis(0, hostId: 41), VerticalAxis(10.1, hostId: 42)],
                [ThickWall(10, hostId: 7)]),
            MinHalf,
            hosts);

        Assert.Equal([7L, 41L, 42L], hosts);
    }

    [Fact]
    public void SquareAtEndTakesWallBeforeGrid()
    {
        double half = UnitManager.MmToFoot(75);
        var hosts = new List<long>();
        RoomLineReach.AppendEndHosts(
            new XYZ(12, 0, 0),
            new XYZ(12, 0, 0),
            half,
            new RoomLineReach.HoleTargets([VerticalAxis(12.1, hostId: 41)], [ThickWall(12, hostId: 7)]),
            MinHalf,
            hosts);

        Assert.Equal([7L, 41L], hosts);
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
            new RoomLineReach.HoleTargets(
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
    public void CrossingWallOnSpanIsCollected()
    {
        var hosts = new List<long>();
        RoomLineReach.AppendCrossingWallHosts(Line(), [ThickWall(5, hostId: 7), ThickWall(0, hostId: 8)], MinHalf, hosts);

        Assert.Equal([7L, 8L], hosts);
    }

    [Fact]
    public void CrossingTakesWallAtMinWidthAndAtFarEnd()
    {
        var hosts = new List<long>();
        RoomLineReach.AppendCrossingWallHosts(
            Line(),
            [VerticalAxis(10, halfWidth: MinHalf, hostId: 9)],
            MinHalf,
            hosts);

        Assert.Equal([9L], hosts);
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

    [Fact]
    public void OwnParallelWallHoldsNewAxisWithinTheLimit()
    {
        double limit = DimensionThresholds.OwnWallMaxMm;
        PlanWallAxes.Axis wall = HorizontalWall(0);
        XYZ normal = Line().ShiftNormal;

        Assert.Null(PlanWallAxes.FarOwnWall([wall], normal, UnitManager.MmToFoot(limit), limit));
        Assert.Null(PlanWallAxes.FarOwnWall([wall], normal, -UnitManager.MmToFoot(limit), limit));
        Assert.Equal(wall, PlanWallAxes.FarOwnWall([wall], normal, UnitManager.MmToFoot(limit + 1), limit)?.Wall);
    }

    [Fact]
    public void EveryOwnParallelWallHolds()
    {
        double limit = DimensionThresholds.OwnWallMaxMm;
        PlanWallAxes.Axis near = HorizontalWall(0);
        PlanWallAxes.Axis opposite = HorizontalWall(UnitManager.MmToFoot(limit + 500));

        Assert.Equal(opposite, PlanWallAxes.FarOwnWall([near, opposite], Line().ShiftNormal, 0, limit)?.Wall);
    }

    [Fact]
    public void PerpendicularOwnWallDoesNotHold()
    {
        PlanWallAxes.Axis end = VerticalAxis(x: 1000);

        Assert.Null(PlanWallAxes.FarOwnWall([end], Line().ShiftNormal, 500, DimensionThresholds.OwnWallMaxMm));
        Assert.Null(PlanWallAxes.FarOwnWall([], Line().ShiftNormal, 500, DimensionThresholds.OwnWallMaxMm));
    }

    [Fact]
    public void PerpShiftPastParallelWallAxisIsForbidden()
    {
        RoomLineCornerJoin.AxisSpan line = Line();
        PlanWallAxes.Axis wall = HorizontalWall(0);
        double limit = UnitManager.MmToFoot(DimensionThresholds.ParallelWallAxisMaxMm);
        double? found = PlanWallAxes.NearestParallelAxisPerp(line, [wall]);
        Assert.NotNull(found);
        double axis = found.Value;

        Assert.True(PlanWallAxes.WithinWallAxis(Math.Abs(limit - axis)));
        Assert.False(PlanWallAxes.WithinWallAxis(Math.Abs(limit + UnitManager.MmToFoot(1) - axis)));
    }

    [Fact]
    public void ShiftIsFreeWhenParallelWallDoesNotOverlap()
    {
        PlanWallAxes.Axis far = new(new XYZ(100, 0, 0), new XYZ(1, 0, 0), 10, 0.1);
        Assert.Null(PlanWallAxes.NearestParallelAxisPerp(Line(), [far]));
    }

    [Fact]
    public void NegativeDirectionStillUsesWallAxis()
    {
        var line = new RoomLineCornerJoin.AxisSpan(new XYZ(-1, 0, 0), new XYZ(0, -1, 0), 0, 10, 0);
        PlanWallAxes.Axis wall = new(new XYZ(-20, 0, 0), new XYZ(1, 0, 0), 40, 0.1);
        double limit = UnitManager.MmToFoot(DimensionThresholds.ParallelWallAxisMaxMm);
        double? found = PlanWallAxes.NearestParallelAxisPerp(line, [wall]);
        Assert.NotNull(found);
        double axis = found.Value;

        Assert.True(PlanWallAxes.WithinWallAxis(Math.Abs(limit - axis)));
        Assert.False(PlanWallAxes.WithinWallAxis(Math.Abs(limit + UnitManager.MmToFoot(1) - axis)));
    }

    [Fact]
    public void CloserWallWithoutOverlapLosesToFartherOverlap()
    {
        PlanWallAxes.Axis beside = new(new XYZ(100, 0, 0), new XYZ(1, 0, 0), 10, 0.1);
        PlanWallAxes.Axis under = new(new XYZ(-10, 5, 0), new XYZ(1, 0, 0), 40, 0.1);
        Assert.Equal(5, PlanWallAxes.NearestParallelAxisPerp(Line(), [beside, under]));
    }

    [Fact]
    public void MovingAwayIsAllowedEvenInsideTheLimit()
    {
        Assert.Null(PlanWallAxes.BlockingParallelWall(
            Span(0, 3000, 400), Span(0, 3000, 200), Span(0, 3000, 400), [ParallelWall(0)], 500));
    }

    [Fact]
    public void MovingCloserThanPairPriorIsBlockedEvenInsideTheLimit()
    {
        // Обе были в 200 мм — к стене до 100 мм нельзя: ближе прежнего зазора пары.
        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.BlockingParallelWall(
            Span(0, 3000, 100), Span(0, 3000, 200), Span(0, 3000, 200), [ParallelWall(0)], 500);

        Assert.Equal(7, block?.Wall.HostId);
        Assert.Equal(200, block?.BoundMm);
        Assert.Equal(100, UnitManager.FootToWholeMm(block!.Value.Gap));
    }

    [Fact]
    public void PartnerAlreadyAtNewGapAllowsMovedLineInsideTheLimit()
    {
        // Сосед уже в 300 мм (< 500), стена перекрывает обе; сдвиг на его ось не ближе — можно.
        Assert.Null(PlanWallAxes.BlockingParallelWall(
            Span(0, 5000, 0), Span(0, 3000, 600), Span(3000, 5000, 0), [LongParallelWall(-300)], 500));
    }

    [Fact]
    public void PartnerAlreadyCloserDoesNotAllowCloserThanThatGap()
    {
        // Сосед в 300 мм; новая ось в 200 мм — ближе прежнего зазора пары.
        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.BlockingParallelWall(
            Span(0, 5000, -100), Span(0, 3000, 600), Span(3000, 5000, 0), [LongParallelWall(-300)], 500);

        Assert.Equal(7, block?.Wall.HostId);
        Assert.Equal(300, block?.BoundMm);
        Assert.Equal(200, UnitManager.FootToWholeMm(block!.Value.Gap));
    }

    [Fact]
    public void PartnerOnWallAxisDoesNotZeroTheLimit()
    {
        // Сосед на оси стены (prior 0) порог не ослабляет — к стене до 100 мм нельзя.
        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.BlockingParallelWall(
            Span(0, 5000, 100), Span(0, 3000, 600), Span(3000, 5000, 0), [LongParallelWall(0)], 500);

        Assert.Equal(7, block?.Wall.HostId);
        Assert.Equal(500, block?.BoundMm);
        Assert.Equal(100, UnitManager.FootToWholeMm(block!.Value.Gap));
    }

    [Fact]
    public void HardFloorBlocksAxisWhereLineAlreadyStood()
    {
        // Сосед уже в 100 мм от стены, ось на его месте: без пола — можно, с полом 300 мм — нельзя.
        Assert.Null(PlanWallAxes.BlockingParallelWall(
            Span(0, 5000, 100), Span(0, 3000, 600), Span(3000, 5000, 100), [LongParallelWall(0)], 500));

        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.BlockingParallelWall(
            Span(0, 5000, 100), Span(0, 3000, 600), Span(3000, 5000, 100), [LongParallelWall(0)], 500, 300);

        Assert.Equal(7, block?.Wall.HostId);
        Assert.Equal(300, block?.BoundMm);
        Assert.Equal(100, UnitManager.FootToWholeMm(block!.Value.Gap));
    }

    [Fact]
    public void HardFloorAllowsExactlyTheFloor()
    {
        Assert.Null(PlanWallAxes.BlockingParallelWall(
            Span(0, 5000, 300), Span(0, 3000, 600), Span(3000, 5000, 300), [LongParallelWall(0)], 500, 300));
    }

    [Fact]
    public void HardFloorIgnoresWallWithoutOverlap()
    {
        Assert.Null(PlanWallAxes.BlockingParallelWall(
            Span(0, 5000, 100), Span(0, 3000, 600), Span(3000, 5000, 100), [Wall(100000, 2000, 0)], 500, 300));
    }

    [Fact]
    public void HardFloorBlocksMovingAwayThatStaysInsideTheFloor()
    {
        // Обе линии уходят от стены (100 и 150 мм), но ось на 150 мм всё ещё ближе пола.
        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.BlockingParallelWall(
            Span(0, 5000, 150), Span(0, 3000, 100), Span(3000, 5000, 150), [LongParallelWall(0)], 500, 300);

        Assert.Equal(300, block?.BoundMm);
        Assert.Equal(150, UnitManager.FootToWholeMm(block!.Value.Gap));
    }

    [Fact]
    public void FloorAboveLimitRaisesTheBoundAndTheCrossingBound()
    {
        // Пол 700 мм выше порога 500 мм: ось на 600 мм от стены уже не проходит, переход через ось стены — тоже 700.
        Assert.Equal(700, PlanWallAxes.BlockingParallelWall(
            Span(0, 3000, 600), Span(0, 3000, 900), Span(0, 3000, 600), [ParallelWall(0)], 500, 700)?.BoundMm);
        Assert.Equal(700, PlanWallAxes.BlockingParallelWall(
            Span(0, 3000, -600), Span(0, 3000, 200), Span(0, 3000, -600), [ParallelWall(0)], 500, 700)?.BoundMm);
    }

    [Fact]
    public void HardFloorIsNotCheckedWhenNothingMoves()
    {
        // Обе линии на месте на 100 мм от стены: склейка ничего не двигает, пол не читается.
        Assert.Null(PlanWallAxes.BlockingParallelWall(
            Span(0, 5000, 100), Span(0, 3000, 100), Span(3000, 5000, 100), [LongParallelWall(0)], 500, 300));
    }

    [Fact]
    public void WallLongerThanLineStillBlocks()
    {
        // Обе уходили с 600 мм — длинная стена не отменяет порог.
        var wall = new PlanWallAxes.Axis(
            new XYZ(UnitManager.MmToFoot(-5000), UnitManager.MmToFoot(-300), 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(13000), 0, 9);

        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.BlockingParallelWall(
            Span(0, 3000, 0), Span(0, 3000, 600), Span(0, 3000, 600), [wall], 500);

        Assert.Equal(9, block?.Wall.HostId);
        Assert.Equal(500, block?.BoundMm);
    }

    [Fact]
    public void SameShiftMergeAxisIsTheFartherLine()
    {
        DimLine far = ShiftLine(XYZ.BasisY, 600, 5);
        DimLine near = ShiftLine(XYZ.BasisY, 0, 20);
        MergeFrame pair = MergeFrame.Of(near, far);

        Assert.Equal(pair.ItemPerpOffset, pair.AxisPerp);
        Assert.NotEqual(pair.Frame.PerpOffset, pair.AxisPerp);
    }

    [Fact]
    public void OpposingShiftMergeAxisIsTheMiddle()
    {
        MergeFrame pair = MergeFrame.Of(ShiftLine(XYZ.BasisY, 0), ShiftLine(XYZ.BasisY.Negate(), 600));

        Assert.Equal(pair.MidPerpOffset, pair.AxisPerp);
    }

    private static DimLine ShiftLine(XYZ normal, double perpMm, double lengthFt = 10) =>
        new(XYZ.BasisX, normal, 0, lengthFt, UnitManager.MmToFoot(perpMm), []);

    [Fact]
    public void CrossingWallAxisTakesFullLimit()
    {
        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.BlockingParallelWall(
            Span(0, 3000, -400), Span(0, 3000, 200), Span(0, 3000, -400), [ParallelWall(0)], 500);

        Assert.Equal(500, block?.BoundMm);
        Assert.Equal(400, UnitManager.FootToWholeMm(block!.Value.Gap));
    }

    [Fact]
    public void UnmovedLineAndWallBesideMovedLineDoNotBlock()
    {
        Assert.Null(PlanWallAxes.BlockingParallelWall(
            Span(0, 5000, 0), Span(0, 2500, 0), Span(2600, 5000, 300), [ParallelWall(40)], 500));
    }

    [Fact]
    public void WallAtLimitIsAllowed()
    {
        Assert.Null(PlanWallAxes.BlockingParallelWall(
            Span(0, 3000, 0), Span(0, 3000, 600), Span(0, 3000, 0), [ParallelWall(-500)], 500));
    }

    [Fact]
    public void WallOutsideTheOldBandStillBlocksInsideTheLimit()
    {
        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.BlockingParallelWall(
            Span(0, 3000, 400), Span(0, 3000, 0), Span(0, 3000, 100), [ParallelWall(800)], 500);

        Assert.Equal(7, block?.Wall.HostId);
        Assert.Equal(500, block?.BoundMm);
    }

    [Fact]
    public void WallBetweenAxisAndMovedLineBlocksFarFromAxis()
    {
        // Ось на y = 0, линия уходит с 1200: стена на y = 600 в 600 мм от оси (дальше порога) всё равно между ними.
        Assert.Equal(7, PlanWallAxes.WallBetween(Span(0, 3000, 0), Span(0, 3000, 1200), [ParallelWall(600)])?.HostId);
    }

    [Fact]
    public void WallBetweenIgnoresWallBesideOrWithoutOverlapOrUnmovedLine()
    {
        Assert.Null(PlanWallAxes.WallBetween(Span(0, 3000, 0), Span(0, 3000, 1200), [ParallelWall(-300)]));
        Assert.Null(PlanWallAxes.WallBetween(Span(0, 3000, 0), Span(2600, 5000, 1200), [ParallelWall(600)]));
        Assert.Null(PlanWallAxes.WallBetween(Span(0, 3000, 0), Span(0, 3000, 0), [ParallelWall(0)]));
    }

    [Fact]
    public void WallBetweenIsStrict()
    {
        Assert.Null(PlanWallAxes.WallBetween(Span(0, 3000, 0), Span(0, 3000, 1200), [ParallelWall(0)]));
        Assert.Null(PlanWallAxes.WallBetween(Span(0, 3000, 0), Span(0, 3000, 1200), [ParallelWall(1200)]));
    }

    [Fact]
    public void WallBetweenCoverageIsZeroWithoutWallBetween()
    {
        Assert.Equal(0, PlanWallAxes.WallBetweenCoverage(Span(0, 3000, 0), Span(0, 3000, 1200), []));
        Assert.Equal(0, PlanWallAxes.WallBetweenCoverage(Span(0, 3000, 0), Span(0, 3000, 1200), [ParallelWall(-300)]));
        Assert.Equal(0, PlanWallAxes.WallBetweenCoverage(Span(0, 3000, 0), Span(0, 3000, 1200), [ParallelWall(1200)]));
    }

    [Fact]
    public void WallBetweenCoverageTakesTheMostCoveredLine()
    {
        // Стена 500…2500 между линиями: 2000 из 3000 — две трети; короткая линия 600…2400 перекрыта полностью.
        Assert.Equal(2d / 3, PlanWallAxes.WallBetweenCoverage(Span(0, 3000, 0), Span(0, 3000, 1200), [ParallelWall(600)]), 9);
        Assert.Equal(1, PlanWallAxes.WallBetweenCoverage(Span(0, 3000, 0), Span(600, 2400, 1200), [ParallelWall(600)]));
    }

    [Fact]
    public void WallBetweenCoverageJoinsWallsWithoutCountingOverlapTwice()
    {
        PlanWallAxes.Axis[] overlapping = [ParallelWall(600), ParallelWall(700)];
        Assert.Equal(2d / 3, PlanWallAxes.WallBetweenCoverage(Span(0, 3000, 0), Span(0, 3000, 1200), overlapping), 9);
        Assert.Equal(1, PlanWallAxes.WallBetweenCoverage(Span(500, 2500, 0), Span(500, 2500, 1200), overlapping));
    }

    // Порог WallBetweenMaxMm (1000 мм): перекрытие 1000 мм и меньше не блокирует, больше — блокирует.
    [Theory]
    [InlineData(500, false)]
    [InlineData(1000, false)]
    [InlineData(1100, true)]
    [InlineData(3000, true)]
    public void WallBetweenBlocksOnlyAboveMaxMm(double wallLengthMm, bool blocked) =>
        Assert.Equal(blocked, PlanWallAxes.WallBetween(Span(0, 3000, 0), Span(0, 3000, 1200), [Wall(0, wallLengthMm, 600)]) is not null);

    // Стены считаются вместе, перекрытое дважды не складывается: две стены по 600 мм со сдвигом 400 покрывают 1000 — ровно порог, не блокирует.
    [Fact]
    public void WallBetweenCountsOverlappingWallsOnce()
    {
        Assert.Null(PlanWallAxes.WallBetween(Span(0, 3000, 0), Span(0, 3000, 1200), [Wall(0, 600, 600), Wall(400, 600, 600)]));
        Assert.NotNull(PlanWallAxes.WallBetween(Span(0, 3000, 0), Span(0, 3000, 1200), [Wall(0, 600, 600), Wall(400, 700, 600)]));
    }

    private static RoomLineCornerJoin.AxisSpan Span(double alongMinMm, double alongMaxMm, double perpMm) =>
        Line(UnitManager.MmToFoot(alongMinMm), UnitManager.MmToFoot(alongMaxMm), UnitManager.MmToFoot(perpMm));

    private static PlanWallAxes.Axis Wall(double alongMm, double lengthMm, double perpMm) =>
        new(
            new XYZ(UnitManager.MmToFoot(alongMm), UnitManager.MmToFoot(perpMm), 0),
            new XYZ(1, 0, 0),
            UnitManager.MmToFoot(lengthMm),
            0,
            7);

    private static PlanWallAxes.Axis ParallelWall(double perpMm) =>
        new(
            new XYZ(UnitManager.MmToFoot(500), UnitManager.MmToFoot(perpMm), 0),
            new XYZ(1, 0, 0),
            UnitManager.MmToFoot(2000),
            0,
            7);

    private static PlanWallAxes.Axis LongParallelWall(double perpMm) =>
        new(
            new XYZ(UnitManager.MmToFoot(-1000), UnitManager.MmToFoot(perpMm), 0),
            new XYZ(1, 0, 0),
            UnitManager.MmToFoot(8000),
            0,
            7);

    private static PlanWallAxes.Axis HorizontalWall(double y, double halfWidth = 0) =>
        new(new XYZ(-10, y, 0), new XYZ(1, 0, 0), 40, halfWidth);
}
