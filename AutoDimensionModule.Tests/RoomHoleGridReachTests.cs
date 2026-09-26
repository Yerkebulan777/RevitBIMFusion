using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

// Правила дотяга конца.
// Линия дыры — вдоль X, интервал [0, 10]; Max-конец — x = 10, луч +X, Min-конец — −X.
// Стена толще MinHalf (полутолщина > 0.1). Расстояние — до оси, не до грани.
public class RoomHoleGridReachTests
{
    private const double MinHalf = 0.1;

    private static RoomLineCornerJoin.AxisSpan Line(double alongMin = 0, double alongMax = 10, double perpOffset = 0) =>
        new(new XYZ(1, 0, 0), new XYZ(0, 1, 0), alongMin, alongMax, perpOffset);

    private static RoomHoleGridReach.Axis VerticalAxis(double x, double halfWidth = 0, double y = -20, double length = 40) =>
        new(new XYZ(x, y, 0), new XYZ(0, 1, 0), length, halfWidth);

    private static RoomHoleGridReach.Axis ThickWall(double x, double halfWidth = 0.2) =>
        VerticalAxis(x, halfWidth);

    private static RoomHoleGridReach.Reach MaxEndReach(
        RoomHoleGridReach.HoleTargets targets, double maxReach = double.PositiveInfinity, double openEnd = 0) =>
        RoomHoleGridReach.ResolveReach(
            Line(), Line().AlongMax, Line().Direction, targets, MinHalf, maxReach, openEnd);

    [Fact]
    public void GridWithinMaxBeatsNearerWall()
    {
        // Ось Grid на 2 (в пределах 3), ось стены на 1: сетка побеждает и проходит ось на openEnd.
        RoomHoleGridReach.HoleTargets targets = new([VerticalAxis(12)], [ThickWall(11)]);

        RoomHoleGridReach.Reach reach = MaxEndReach(targets, maxReach: 3, openEnd: 0.5);

        Assert.Equal(2.5, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Grid, reach.Target);
    }

    [Fact]
    public void GridWinsWhenCloserThanThickWall()
    {
        // Ось Grid на 2 от конца, ось стены на 4: сетка ближе — к оси.
        RoomHoleGridReach.HoleTargets targets = new([VerticalAxis(12)], [ThickWall(14)]);

        RoomHoleGridReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(2.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Grid, reach.Target);
    }

    [Fact]
    public void WallWinsWhenGridIsPastMax()
    {
        // Ось стены на 2, ось Grid на 5 при пределе 3. Сетка дальше предела, конец встаёт на ось стены.
        RoomHoleGridReach.HoleTargets targets = new([VerticalAxis(15)], [ThickWall(12)]);

        RoomHoleGridReach.Reach reach = MaxEndReach(targets, maxReach: 3);

        Assert.Equal(2.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Wall, reach.Target);
    }

    [Fact]
    public void EqualDistanceWithinMaxPrefersGrid()
    {
        RoomHoleGridReach.HoleTargets targets = new([VerticalAxis(12)], [ThickWall(12)]);

        RoomHoleGridReach.Reach reach = MaxEndReach(targets, maxReach: 3);

        Assert.Equal(2.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Grid, reach.Target);
    }

    [Fact]
    public void ThinWallDoesNotBeatGrid()
    {
        // Стена ближе, но полутолщина 0.05 не больше порога 0.1 — остаётся ось Grid.
        RoomHoleGridReach.HoleTargets targets = new([VerticalAxis(13)], [VerticalAxis(11, halfWidth: 0.05)]);

        RoomHoleGridReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(3.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Grid, reach.Target);
    }

    [Fact]
    public void WallUsedWhenNoGrid()
    {
        // Ось 12.4, полутолщина 0.2: до середины 2.4, не до грани 2.2.
        RoomHoleGridReach.HoleTargets targets = new([], [ThickWall(12.4)]);

        RoomHoleGridReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(2.4, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Wall, reach.Target);
    }

    [Fact]
    public void FlushEndExtendsToWallAxis()
    {
        // Конец уже на грани (ось 10.2, полутолщина 0.2). Дотяг до середины — 0.2, не ноль.
        RoomHoleGridReach.HoleTargets targets = new([], [ThickWall(10.2)]);

        RoomHoleGridReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(0.2, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Wall, reach.Target);
    }

    [Fact]
    public void EndCapWithinHalfWidthStillReachesAxis()
    {
        // Отрезок оси начинается на y = 0.25, луч идёт по y = 0. Торц в пределах полутолщины 0.3.
        var endCap = VerticalAxis(x: 12, halfWidth: 0.3, y: 0.25, length: 10);

        RoomHoleGridReach.Reach reach = MaxEndReach(new RoomHoleGridReach.HoleTargets([], [endCap]));

        Assert.Equal(2.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Wall, reach.Target);
    }

    [Fact]
    public void NoTargetsNoReach()
    {
        RoomHoleGridReach.Reach reach = MaxEndReach(new RoomHoleGridReach.HoleTargets([], []));

        Assert.Equal(0.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.None, reach.Target);
    }

    [Fact]
    public void NoTargetsUsesOpenEnd()
    {
        RoomHoleGridReach.Reach reach = MaxEndReach(new RoomHoleGridReach.HoleTargets([], []), maxReach: 3, openEnd: 0.5);

        Assert.Equal(0.5, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.None, reach.Target);
    }

    [Fact]
    public void OpenEndDoesNotMoveFrozenEnd()
    {
        (RoomHoleGridReach.Reach min, RoomHoleGridReach.Reach max) = RoomHoleGridReach.ResolveEnds(
            Line(),
            new RoomHoleGridReach.HoleTargets([VerticalAxis(2)], []),
            MinHalf,
            maxReach: 3,
            openEnd: 0.5);

        Assert.Equal(0.0, min.Distance, 6);
        Assert.Equal(0.5, max.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.None, max.Target);
    }

    [Fact]
    public void GridCloseToEndStillBinds()
    {
        RoomHoleGridReach.Reach reach = MaxEndReach(new RoomHoleGridReach.HoleTargets([VerticalAxis(10.4)], []));

        Assert.Equal(0.4, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Grid, reach.Target);
    }

    [Fact]
    public void MinEndRayGoesOpposite()
    {
        RoomLineCornerJoin.AxisSpan line = Line();
        RoomHoleGridReach.HoleTargets targets = new([VerticalAxis(-2), VerticalAxis(13)], []);

        RoomHoleGridReach.Reach reach = RoomHoleGridReach.ResolveReach(
            line, line.AlongMin, line.Direction.Negate(), targets, MinHalf, maxReach: double.PositiveInfinity, openEnd: 0);

        Assert.Equal(2.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Grid, reach.Target);
    }

    [Fact]
    public void GridBehindMaxEndNotHit()
    {
        RoomHoleGridReach.Reach reach = MaxEndReach(new RoomHoleGridReach.HoleTargets([VerticalAxis(-3)], []));

        Assert.Equal(0.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.None, reach.Target);
    }

    [Fact]
    public void PerpOffsetLineMeasuresFromItsOwnRow()
    {
        RoomLineCornerJoin.AxisSpan line = Line(perpOffset: 2);

        RoomHoleGridReach.Reach reach = RoomHoleGridReach.ResolveReach(
            line, line.AlongMax, line.Direction, new RoomHoleGridReach.HoleTargets([VerticalAxis(12)], []), MinHalf, maxReach: double.PositiveInfinity, openEnd: 0);

        Assert.Equal(2.0, reach.Distance, 6);
    }

    [Fact]
    public void CrossingGridHoldsOnlyTheNearerEnd()
    {
        // Ось на x = 2 ближе к Min. Max дотягивается к оси на x = 14.
        (RoomHoleGridReach.Reach min, RoomHoleGridReach.Reach max) = RoomHoleGridReach.ResolveEnds(
            Line(),
            new RoomHoleGridReach.HoleTargets([VerticalAxis(2), VerticalAxis(14)], []),
            MinHalf,
            maxReach: double.PositiveInfinity,
            openEnd: 0);

        Assert.Equal(0.0, min.Distance, 6);
        Assert.Equal(4.0, max.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.None, min.Target);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Grid, max.Target);
    }

    [Fact]
    public void CrossingGridAtMidpointHoldsBothEnds()
    {
        (RoomHoleGridReach.Reach min, RoomHoleGridReach.Reach max) = RoomHoleGridReach.ResolveEnds(
            Line(),
            new RoomHoleGridReach.HoleTargets([VerticalAxis(5), VerticalAxis(-2), VerticalAxis(14)], []),
            MinHalf,
            maxReach: double.PositiveInfinity,
            openEnd: 0);

        Assert.Equal(0.0, min.Distance, 6);
        Assert.Equal(0.0, max.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.None, min.Target);
        Assert.Equal(RoomHoleGridReach.ReachTarget.None, max.Target);
    }

    [Fact]
    public void ResolveEndsFillsMinAndMaxIndependently()
    {
        (RoomHoleGridReach.Reach min, RoomHoleGridReach.Reach max) = RoomHoleGridReach.ResolveEnds(
            Line(),
            new RoomHoleGridReach.HoleTargets([VerticalAxis(-2), VerticalAxis(12)], []),
            MinHalf,
            maxReach: double.PositiveInfinity,
            openEnd: 0);

        Assert.Equal(2.0, min.Distance, 6);
        Assert.Equal(2.0, max.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Grid, min.Target);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Grid, max.Target);
    }

    [Fact]
    public void SkewAxisIsNotPerpendicularTarget()
    {
        var skew = new RoomHoleGridReach.Axis(new XYZ(5, -20, 0), new XYZ(0.7071067811865476, 0.7071067811865476, 0), 40, 0);
        RoomHoleGridReach.HoleTargets targets = new([skew], [skew]);

        RoomHoleGridReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(0.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.None, reach.Target);
    }

    [Fact]
    public void ShortAxisMissingRayIsNotHit()
    {
        var shortAxis = new RoomHoleGridReach.Axis(new XYZ(12, 5, 0), new XYZ(0, 1, 0), 3, 0);

        RoomHoleGridReach.Reach reach = MaxEndReach(new RoomHoleGridReach.HoleTargets([shortAxis], []));

        Assert.Equal(0.0, reach.Distance, 6);
    }

    [Fact]
    public void AxisHitUsesWallAxisNotFace()
    {
        double? distance = RoomHoleGridReach.NearestAxisHit(Line(), 5, new XYZ(0, 1, 0), [HorizontalWall(6, halfWidth: 1)]);

        Assert.Equal(6.0, distance.GetValueOrDefault(), 6);
    }

    [Fact]
    public void AxisHitKeepsNearerWall()
    {
        double? distance = RoomHoleGridReach.NearestAxisHit(
            Line(),
            5,
            new XYZ(0, 1, 0),
            [HorizontalWall(10), HorizontalWall(4)]);

        Assert.Equal(4.0, distance.GetValueOrDefault(), 6);
    }

    [Fact]
    public void AxisHitIgnoresWallBehindRay()
    {
        double? distance = RoomHoleGridReach.NearestAxisHit(Line(), 5, new XYZ(0, 1, 0), [HorizontalWall(-4)]);

        Assert.Null(distance);
    }

    [Fact]
    public void AxisGapMmRoundsToWholeMillimeters()
    {
        int gapMm = RoomHoleGridReach.AxisGapMm(Line(), [HorizontalWall(6, halfWidth: 1)]);

        Assert.Equal(1829, gapMm);
    }

    [Fact]
    public void AxisGapMmTakesMinimumInteriorStation()
    {
        // Стыки шага 1500 мм на линии [0, 10] футов. Ближняя стена только у дальнего стыка.
        RoomHoleGridReach.Axis far = new(new XYZ(-1, 6, 0), new XYZ(1, 0, 0), 8, 0);
        RoomHoleGridReach.Axis near = new(new XYZ(9, 2, 0), new XYZ(1, 0, 0), 1.5, 0);

        int gapMm = RoomHoleGridReach.AxisGapMm(Line(), [far, near]);

        Assert.Equal(610, gapMm);
    }

    [Fact]
    public void AxisGapMmIgnoresEndpoints()
    {
        RoomHoleGridReach.Axis atStart = new(new XYZ(-0.2, 1, 0), new XYZ(1, 0, 0), 0.5, 0);

        int gapMm = RoomHoleGridReach.AxisGapMm(Line(), [atStart, HorizontalWall(6)]);

        Assert.Equal(1829, gapMm);
    }

    [Fact]
    public void AxisGapMmOnShortLineUsesMiddle()
    {
        // 6 футов короче 3000 мм: середина, не стык 1500 мм, где стена ближе.
        RoomHoleGridReach.Axis atMiddle = new(new XYZ(-1, 6, 0), new XYZ(1, 0, 0), 5, 0);
        RoomHoleGridReach.Axis atStep = new(new XYZ(4.5, 2, 0), new XYZ(1, 0, 0), 2, 0);

        int gapMm = RoomHoleGridReach.AxisGapMm(Line(alongMax: 6), [atMiddle, atStep]);

        Assert.Equal(1829, gapMm);
    }

    [Fact]
    public void AxisGapMmIsMaxWhenNoWall()
    {
        int gapMm = RoomHoleGridReach.AxisGapMm(Line(), []);

        Assert.Equal(int.MaxValue, gapMm);
    }

    [Fact]
    public void WallWithinCapIgnoresNearerGrid()
    {
        double reach = WallOrGrid(walls: [ThickWall(12)], grids: [VerticalAxis(11)], maxReach: 5);

        Assert.Equal(2.0, reach, 6);
    }

    [Fact]
    public void MissingWallReachesGridWithinLimit()
    {
        double reach = WallOrGrid(walls: [], grids: [VerticalAxis(12)], maxReach: 3);

        Assert.Equal(2.0, reach, 6);
    }

    [Fact]
    public void GridPastLimitUsesOpenEnd()
    {
        double reach = WallOrGrid(walls: [], grids: [VerticalAxis(14)], maxReach: 3, openEnd: 0.5);

        Assert.Equal(0.5, reach, 6);
    }

    [Fact]
    public void MissingWallAndGridUsesOpenEnd()
    {
        double reach = WallOrGrid(walls: [], grids: [], maxReach: 3, openEnd: 0.5);

        Assert.Equal(0.5, reach, 6);
    }

    [Fact]
    public void WallPastMaxReachesGridWithinMax()
    {
        double reach = WallOrGrid(walls: [ThickWall(20)], grids: [VerticalAxis(12)], maxReach: 5, openEnd: 0.5);

        Assert.Equal(2.5, reach, 6);
    }

    [Fact]
    public void WallAndGridPastMaxUseOpenEnd()
    {
        double reach = WallOrGrid(walls: [ThickWall(20)], grids: [VerticalAxis(14)], maxReach: 3, openEnd: 0.5);

        Assert.Equal(0.5, reach, 6);
    }

    [Fact]
    public void WallWithinCapPassesCenter()
    {
        double reach = WallOrGrid(walls: [ThickWall(12)], grids: [VerticalAxis(11)], maxReach: 5, pastCenter: 0.4);

        Assert.Equal(2.4, reach, 6);
    }

    [Fact]
    public void ThinWallFallsThroughToGrid()
    {
        double reach = WallOrGrid(walls: [VerticalAxis(11, halfWidth: 0.05)], grids: [VerticalAxis(13)], maxReach: 4);

        Assert.Equal(3.0, reach, 6);
    }

    private static double WallOrGrid(
        RoomHoleGridReach.Axis[] walls,
        RoomHoleGridReach.Axis[] grids,
        double maxReach,
        double openEnd = 0,
        double pastCenter = 0) =>
        RoomHoleGridReach.WallOrGridReach(
            Line(), Line().AlongMax, Line().Direction, walls, grids, MinHalf, maxReach, pastCenter, openEnd);

    private static RoomHoleGridReach.Axis HorizontalWall(double y, double halfWidth = 0) =>
        new(new XYZ(-10, y, 0), new XYZ(1, 0, 0), 40, halfWidth);
}
