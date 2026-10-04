using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

// Правила дотяга конца.
// Линия — вдоль X, интервал [0, 10]; Max-конец — x = 10, луч +X, Min-конец — −X.
// Стена не тоньше MinHalf (полутолщина ≥ 0.1). Расстояние — до оси.
// Стена в своём пределе закрывает ось Grid. Стена с любой стороны гасит Grid другого конца.
// Две оси Grid — ближайший конец; равная дальность — AlongMin. Нет цели — конец стоит.
public class RoomHoleGridReachTests
{
    private const double MinHalf = 0.1;

    private static RoomLineCornerJoin.AxisSpan Line(double alongMin = 0, double alongMax = 10, double perpOffset = 0) =>
        new(new XYZ(1, 0, 0), new XYZ(0, 1, 0), alongMin, alongMax, perpOffset);

    private static RoomHoleGridReach.Axis VerticalAxis(
        double x, double halfWidth = 0, double y = -20, double length = 40, long hostId = 0) =>
        new(new XYZ(x, y, 0), new XYZ(0, 1, 0), length, halfWidth, hostId);

    private static RoomHoleGridReach.Axis ThickWall(double x, double halfWidth = 0.2, long hostId = 0) =>
        VerticalAxis(x, halfWidth, hostId: hostId);

    private static RoomHoleGridReach.Reach MaxEndReach(
        RoomHoleGridReach.HoleTargets targets,
        double maxReach = double.PositiveInfinity,
        double? wallMaxReach = null) =>
        RoomHoleGridReach.ResolveEnds(Line(), targets, MinHalf, maxReach, wallMaxReach ?? maxReach).Max;

    [Fact]
    public void CloserWallBeatsFartherGrid()
    {
        // Ось стены на 1, ось Grid на 2. Стена ближе, конец встаёт на ось.
        RoomHoleGridReach.HoleTargets targets = new([VerticalAxis(12, hostId: 41)], [ThickWall(11, hostId: 7)]);

        RoomHoleGridReach.Reach reach = MaxEndReach(targets, maxReach: 3);

        Assert.Equal(1.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Wall, reach.Target);
        Assert.Equal(7, reach.HostId);
    }

    [Fact]
    public void WallBeatsCloserGrid()
    {
        RoomHoleGridReach.HoleTargets targets = new([VerticalAxis(11, hostId: 41)], [ThickWall(13, hostId: 7)]);

        RoomHoleGridReach.Reach reach = MaxEndReach(targets, maxReach: 5);

        Assert.Equal(3.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Wall, reach.Target);
        Assert.Equal(7, reach.HostId);
    }

    [Fact]
    public void EqualDistancePrefersWall()
    {
        RoomHoleGridReach.HoleTargets targets = new([VerticalAxis(12, hostId: 41)], [ThickWall(12, hostId: 7)]);

        RoomHoleGridReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(2.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Wall, reach.Target);
        Assert.Equal(7, reach.HostId);
    }

    [Fact]
    public void WallAtMinWidthIsATarget()
    {
        RoomHoleGridReach.HoleTargets targets = new([], [ThickWall(12, halfWidth: MinHalf)]);

        RoomHoleGridReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(2.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Wall, reach.Target);
    }

    [Fact]
    public void WallWinsWhenGridIsPastMax()
    {
        RoomHoleGridReach.HoleTargets targets = new([VerticalAxis(15)], [ThickWall(12)]);

        RoomHoleGridReach.Reach reach = MaxEndReach(targets, maxReach: 3);

        Assert.Equal(2.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Wall, reach.Target);
    }

    [Fact]
    public void WallUsedWhenNoGrid()
    {
        // Ось на 12.4: до оси 2.4, дальше конец не идёт.
        RoomHoleGridReach.HoleTargets targets = new([], [ThickWall(12.4)]);

        RoomHoleGridReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(2.4, reach.Distance, 6);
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
    public void NoTargetsStays()
    {
        RoomHoleGridReach.Reach reach = MaxEndReach(new RoomHoleGridReach.HoleTargets([], []), maxReach: 3);

        Assert.Equal(0.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.None, reach.Target);
        Assert.Equal(0, reach.HostId);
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

        RoomHoleGridReach.Reach reach = RoomHoleGridReach.ResolveEnds(
            line, new RoomHoleGridReach.HoleTargets([VerticalAxis(12)], []), MinHalf, maxReach: double.PositiveInfinity, wallMaxReach: double.PositiveInfinity).Max;

        Assert.Equal(2.0, reach.Distance, 6);
    }

    [Fact]
    public void EndsReachOnlyTargetsAhead()
    {
        // Ось на x = 2 позади Max и не по лучу Min. Max дотягивается к оси на x = 14.
        (RoomHoleGridReach.Reach min, RoomHoleGridReach.Reach max) = RoomHoleGridReach.ResolveEnds(
            Line(),
            new RoomHoleGridReach.HoleTargets([VerticalAxis(2), VerticalAxis(14)], []),
            MinHalf,
            maxReach: double.PositiveInfinity,
            wallMaxReach: double.PositiveInfinity);

        Assert.Equal(0.0, min.Distance, 6);
        Assert.Equal(4.0, max.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.None, min.Target);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Grid, max.Target);
    }

    [Fact]
    public void InteriorGridDoesNotBlockEnds()
    {
        (RoomHoleGridReach.Reach min, RoomHoleGridReach.Reach max) = RoomHoleGridReach.ResolveEnds(
            Line(),
            new RoomHoleGridReach.HoleTargets([VerticalAxis(5), VerticalAxis(-2), VerticalAxis(14)], []),
            MinHalf,
            maxReach: double.PositiveInfinity,
            wallMaxReach: double.PositiveInfinity);

        Assert.Equal(2.0, min.Distance, 6);
        Assert.Equal(0.0, max.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Grid, min.Target);
        Assert.Equal(RoomHoleGridReach.ReachTarget.None, max.Target);
    }

    [Fact]
    public void EqualGridKeepsMinEnd()
    {
        (RoomHoleGridReach.Reach min, RoomHoleGridReach.Reach max) = RoomHoleGridReach.ResolveEnds(
            Line(),
            new RoomHoleGridReach.HoleTargets([VerticalAxis(-2), VerticalAxis(12)], []),
            MinHalf,
            maxReach: double.PositiveInfinity,
            wallMaxReach: double.PositiveInfinity);

        Assert.Equal(2.0, min.Distance, 6);
        Assert.Equal(0.0, max.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Grid, min.Target);
        Assert.Equal(RoomHoleGridReach.ReachTarget.None, max.Target);
    }

    [Fact]
    public void NearerGridEndWins()
    {
        (RoomHoleGridReach.Reach min, RoomHoleGridReach.Reach max) = RoomHoleGridReach.ResolveEnds(
            Line(),
            new RoomHoleGridReach.HoleTargets([VerticalAxis(-4), VerticalAxis(12)], []),
            MinHalf,
            maxReach: double.PositiveInfinity,
            wallMaxReach: double.PositiveInfinity);

        Assert.Equal(0.0, min.Distance, 6);
        Assert.Equal(2.0, max.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.None, min.Target);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Grid, max.Target);
    }

    [Fact]
    public void WallOnEitherEndDropsOppositeGrid()
    {
        (RoomHoleGridReach.Reach min, RoomHoleGridReach.Reach max) = RoomHoleGridReach.ResolveEnds(
            Line(),
            new RoomHoleGridReach.HoleTargets([VerticalAxis(11, hostId: 41)], [ThickWall(-1, hostId: 7)]),
            MinHalf,
            maxReach: 5,
            wallMaxReach: 5);

        Assert.Equal(1.0, min.Distance, 6);
        Assert.Equal(0.0, max.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Wall, min.Target);
        Assert.Equal(RoomHoleGridReach.ReachTarget.None, max.Target);
    }

    [Fact]
    public void FartherWallBeatsNearerOppositeGrid()
    {
        (RoomHoleGridReach.Reach min, RoomHoleGridReach.Reach max) = RoomHoleGridReach.ResolveEnds(
            Line(),
            new RoomHoleGridReach.HoleTargets([VerticalAxis(11, hostId: 41)], [ThickWall(-4, hostId: 7)]),
            MinHalf,
            maxReach: 5,
            wallMaxReach: 5);

        Assert.Equal(4.0, min.Distance, 6);
        Assert.Equal(0.0, max.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Wall, min.Target);
        Assert.Equal(7, min.HostId);
        Assert.Equal(RoomHoleGridReach.ReachTarget.None, max.Target);
    }

    [Fact]
    public void BothWallsStay()
    {
        (RoomHoleGridReach.Reach min, RoomHoleGridReach.Reach max) = RoomHoleGridReach.ResolveEnds(
            Line(),
            new RoomHoleGridReach.HoleTargets([], [ThickWall(-2, hostId: 7), ThickWall(14, hostId: 8)]),
            MinHalf,
            maxReach: double.PositiveInfinity,
            wallMaxReach: double.PositiveInfinity);

        Assert.Equal(2.0, min.Distance, 6);
        Assert.Equal(4.0, max.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Wall, min.Target);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Wall, max.Target);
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
    public void ShortPastParallelWallIsRejected()
    {
        // Длинная y=0, короткая y=1200, стена y=400 на перекрытии. Середина до стены, короткая — за ней.
        double yShort = UnitManager.MmToFoot(1200);
        bool past = RoomHoleGridReach.ShortIsPastParallelWall(
            Line(alongMax: UnitManager.MmToFoot(3000)),
            UnitManager.MmToFoot(500),
            UnitManager.MmToFoot(1400),
            yShort,
            [HorizontalWall(UnitManager.MmToFoot(400))]);

        Assert.True(past);
    }

    [Fact]
    public void ShortInFrontOfParallelWallIsKept()
    {
        double yShort = UnitManager.MmToFoot(1200);
        bool past = RoomHoleGridReach.ShortIsPastParallelWall(
            Line(alongMax: UnitManager.MmToFoot(3000)),
            UnitManager.MmToFoot(500),
            UnitManager.MmToFoot(1400),
            yShort,
            [HorizontalWall(UnitManager.MmToFoot(2000))]);

        Assert.False(past);
    }

    [Fact]
    public void ShortOnWallAxisIsNotPastIt()
    {
        double yWall = UnitManager.MmToFoot(1200);
        bool past = RoomHoleGridReach.ShortIsPastParallelWall(
            Line(alongMax: UnitManager.MmToFoot(3000)),
            UnitManager.MmToFoot(500),
            UnitManager.MmToFoot(1400),
            yWall,
            [HorizontalWall(yWall)]);

        Assert.False(past);
    }

    [Fact]
    public void ShortBehindLongLinePastBackwardWallIsRejected()
    {
        double yShort = UnitManager.MmToFoot(-1200);
        bool past = RoomHoleGridReach.ShortIsPastParallelWall(
            Line(alongMax: UnitManager.MmToFoot(3000)),
            UnitManager.MmToFoot(500),
            UnitManager.MmToFoot(1400),
            yShort,
            [HorizontalWall(UnitManager.MmToFoot(-400))]);

        Assert.True(past);
    }

    [Fact]
    public void EqualLengthBlocksWhenEitherLineIsPastTheWall()
    {
        // Стена закрывает 0..4000. Линия A целиком за ней, B выступает на 1500 мм — больше CollinearGapMm.
        double yWall = UnitManager.MmToFoot(400);
        var wall = new RoomHoleGridReach.Axis(new XYZ(0, yWall, 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(4000), 0);
        RoomLineCornerJoin.AxisSpan covered = Line(alongMax: UnitManager.MmToFoot(4000));
        RoomLineCornerJoin.AxisSpan stickingOut = Line(alongMin: UnitManager.MmToFoot(1000), alongMax: UnitManager.MmToFoot(5500), perpOffset: UnitManager.MmToFoot(1200));
        bool past = RoomHoleGridReach.BlocksNested(
            covered, stickingOut.AlongMin, stickingOut.AlongMax, stickingOut.PerpOffset,
            stickingOut, covered.AlongMin, covered.AlongMax, covered.PerpOffset,
            sameLength: true,
            [wall]);

        Assert.True(past);
        Assert.False(RoomHoleGridReach.BlocksNested(
            covered, stickingOut.AlongMin, stickingOut.AlongMax, stickingOut.PerpOffset,
            stickingOut, covered.AlongMin, covered.AlongMax, covered.PerpOffset,
            sameLength: false,
            [wall]));
    }

    [Fact]
    public void ShortBehindAShiftedLongLineIsRejected()
    {
        // Длинная не на нуле нормали: стена между ней и короткой сзади.
        double yLong = UnitManager.MmToFoot(5000);
        bool past = RoomHoleGridReach.ShortIsPastParallelWall(
            Line(alongMax: UnitManager.MmToFoot(2000), perpOffset: yLong),
            0,
            UnitManager.MmToFoot(2000),
            UnitManager.MmToFoot(3800),
            [HorizontalWall(UnitManager.MmToFoot(4400))]);

        Assert.True(past);
    }

    [Fact]
    public void PartialWallBetweenLinesDoesNotHideTheShortOne()
    {
        // Стена между линиями, выступ короткой больше CollinearGapMm.
        double yShort = UnitManager.MmToFoot(1200);
        var partial = new RoomHoleGridReach.Axis(
            new XYZ(UnitManager.MmToFoot(2000), UnitManager.MmToFoot(400), 0),
            new XYZ(1, 0, 0),
            UnitManager.MmToFoot(1000),
            0);
        bool past = RoomHoleGridReach.ShortIsPastParallelWall(
            Line(alongMax: UnitManager.MmToFoot(5000)),
            0,
            UnitManager.MmToFoot(4000),
            yShort,
            [partial]);

        Assert.False(past);
    }

    [Fact]
    public void OverhangOfCollinearGapStillHidesTheShortLine()
    {
        double yShort = UnitManager.MmToFoot(1200);
        double gap = UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);
        double alongMax = UnitManager.MmToFoot(2000);
        var wall = new RoomHoleGridReach.Axis(
            new XYZ(gap, UnitManager.MmToFoot(400), 0),
            new XYZ(1, 0, 0),
            alongMax - gap,
            0);
        bool past = RoomHoleGridReach.ShortIsPastParallelWall(
            Line(alongMax: alongMax),
            0,
            alongMax,
            yShort,
            [wall]);

        Assert.True(past);
    }

    [Fact]
    public void SeveralWallsTogetherHideTheShortLine()
    {
        double y = UnitManager.MmToFoot(400);
        double yShort = UnitManager.MmToFoot(1200);
        RoomHoleGridReach.Axis[] walls =
        [
            new(new XYZ(0, y, 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(1800), 0),
            new(new XYZ(UnitManager.MmToFoot(2200), y, 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(1800), 0),
        ];
        bool past = RoomHoleGridReach.ShortIsPastParallelWall(
            Line(alongMax: UnitManager.MmToFoot(4000)),
            0,
            UnitManager.MmToFoot(4000),
            yShort,
            walls);

        Assert.True(past);
    }

    [Fact]
    public void GapWiderThanCollinearGapSplitsTheCover()
    {
        double y = UnitManager.MmToFoot(400);
        double yShort = UnitManager.MmToFoot(1200);
        RoomHoleGridReach.Axis[] walls =
        [
            new(new XYZ(0, y, 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(1500), 0),
            new(new XYZ(UnitManager.MmToFoot(2600), y, 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(1400), 0),
        ];
        bool past = RoomHoleGridReach.ShortIsPastParallelWall(
            Line(alongMax: UnitManager.MmToFoot(4000)),
            0,
            UnitManager.MmToFoot(4000),
            yShort,
            walls);

        Assert.False(past);
    }

    [Fact]
    public void WallBesideTheLongLineDoesNotHideTheShortOne()
    {
        // Стена только на дальнем конце длинной, перекрытия короткой не касается.
        double yShort = UnitManager.MmToFoot(1200);
        var beside = new RoomHoleGridReach.Axis(
            new XYZ(UnitManager.MmToFoot(2200), UnitManager.MmToFoot(400), 0),
            new XYZ(1, 0, 0),
            UnitManager.MmToFoot(800),
            0);
        bool past = RoomHoleGridReach.ShortIsPastParallelWall(
            Line(alongMax: UnitManager.MmToFoot(3000)),
            UnitManager.MmToFoot(500),
            UnitManager.MmToFoot(1400),
            yShort,
            [beside]);

        Assert.False(past);
    }

    [Fact]
    public void AxisGapMmRoundsToWholeMillimeters()
    {
        int gapMm = RoomHoleGridReach.AxisGapMm(Line(), [HorizontalWall(6, halfWidth: 1)]);

        Assert.Equal(1829, gapMm);
    }

    // Стену позади оси луч не видит: зазор новой оси склейки смотрит только вперёд.
    [Fact]
    public void AxisGapMmIgnoresWallBehindAxis()
    {
        int gapMm = RoomHoleGridReach.AxisGapMm(Line(perpOffset: 3), [HorizontalWall(2), HorizontalWall(6)]);

        Assert.Equal(914, gapMm);
    }

    [Fact]
    public void AxisGapMmTakesMinimumInteriorStation()
    {
        // 2500 мм → 3 равные части (~833 мм). Ближняя стена на дальнем стыке.
        // Стена на отметке 1000 мм от начала в пробу не попадает.
        double lengthFt = UnitManager.MmToFoot(2500);
        double joint = lengthFt * 2.0 / 3.0;
        RoomHoleGridReach.Axis far = new(new XYZ(-1, 6, 0), new XYZ(1, 0, 0), lengthFt + 2, 0);
        RoomHoleGridReach.Axis atJoint = new(new XYZ(joint - 0.15, 2, 0), new XYZ(1, 0, 0), 0.3, 0);
        RoomHoleGridReach.Axis atFixedStep = new(new XYZ(UnitManager.MmToFoot(1000) - 0.05, 1, 0), new XYZ(1, 0, 0), 0.1, 0);

        int gapMm = RoomHoleGridReach.AxisGapMm(Line(alongMax: lengthFt), [far, atJoint, atFixedStep]);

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
        // 6 футов ≈ 1829 мм → две части, единственный стык в середине. Стена у конца не пробуется.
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

    // Линия y = 0, нормаль +Y. Вперёд — грань на 1,5 футах (457 мм), назад — на 3,5 футах (1067 мм). Среднее сторон.
    [Fact]
    public void FaceGapMmAveragesBothSidesToNearFace()
    {
        int gapMm = RoomHoleGridReach.FaceGapMm(Line(), [HorizontalWall(2, halfWidth: 0.5), HorizontalWall(-4, halfWidth: 0.5)]);

        Assert.Equal(762, gapMm);
    }

    // 10 футов ≈ 3048 мм → три части, пробы в серединах. Простенок перед средней пробой — минимум стороны: (305 + 5000) / 2.
    [Fact]
    public void FaceGapMmTakesMinimumProbePerSide()
    {
        RoomHoleGridReach.Axis pier = new(new XYZ(4.5, 1, 0), new XYZ(1, 0, 0), 1, 0);

        int gapMm = RoomHoleGridReach.FaceGapMm(Line(), [HorizontalWall(6), pier]);

        Assert.Equal(2652, gapMm);
    }

    [Fact]
    public void FaceGapMmCountsMissAndFarWallAsCap()
    {
        Assert.Equal(DimLineScore.MissingWallGapMm, RoomHoleGridReach.FaceGapMm(Line(), []));
        Assert.Equal(DimLineScore.MissingWallGapMm, RoomHoleGridReach.FaceGapMm(Line(), [HorizontalWall(30), HorizontalWall(-30)]));
        Assert.Equal(2805, RoomHoleGridReach.FaceGapMm(Line(), [HorizontalWall(2)]));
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
        RoomHoleGridReach.Reach reach = MaxEndReach(
            new([VerticalAxis(11, hostId: 41)], [ThickWall(10, hostId: 7)]),
            maxReach: 5);

        Assert.Equal(0.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Wall, reach.Target);
        Assert.Equal(7, reach.HostId);
    }

    [Fact]
    public void WallBeyondOwnCapFallsThroughToGrid()
    {
        RoomHoleGridReach.Reach reach = MaxEndReach(
            new([VerticalAxis(13, hostId: 41)], [ThickWall(12, hostId: 7)]),
            maxReach: 5,
            wallMaxReach: 1);

        Assert.Equal(3.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Grid, reach.Target);
        Assert.Equal(41, reach.HostId);
    }

    [Fact]
    public void WallWithinCapStopsAtAxis()
    {
        RoomHoleGridReach.Reach reach = MaxEndReach(
            new([VerticalAxis(14, hostId: 9)], [ThickWall(12, hostId: 7)]),
            maxReach: 5);

        Assert.Equal(2.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Wall, reach.Target);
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
        RoomHoleGridReach.AppendEndHosts(
            new XYZ(0, 0, 0),
            new XYZ(10, 0, 0),
            half,
            new RoomHoleGridReach.HoleTargets(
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
        RoomHoleGridReach.AppendEndHosts(
            new XYZ(12, 0, 0),
            new XYZ(12, 0, 0),
            half,
            new RoomHoleGridReach.HoleTargets([VerticalAxis(12.1, hostId: 41)], [ThickWall(12, hostId: 7)]),
            MinHalf,
            hosts);

        Assert.Equal([7L, 41L], hosts);
    }

    [Fact]
    public void SquareSkipsThinWallAndDistantAxis()
    {
        double half = UnitManager.MmToFoot(75);
        var hosts = new List<long>();
        RoomHoleGridReach.AppendEndHosts(
            new XYZ(10, 0, 0),
            new XYZ(10, 0, 0),
            half,
            new RoomHoleGridReach.HoleTargets(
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
        RoomHoleGridReach.Axis endCap = VerticalAxis(x: 12, halfWidth: 0.3, y: 0.25, length: 10, hostId: 7);
        var hosts = new List<long>();
        XYZ end = new(12, 0, 0);
        RoomHoleGridReach.AppendEndHosts(end, end, half, new([], [endCap]), MinHalf, hosts);

        Assert.Equal([7L], hosts);
    }

    [Fact]
    public void OwnParallelWallHoldsNewAxisWithinTheLimit()
    {
        double limit = DimensionThresholds.SameShiftWallAxisMm;
        RoomHoleGridReach.Axis wall = HorizontalWall(0);
        XYZ normal = Line().ShiftNormal;

        Assert.Null(RoomHoleGridReach.FarOwnWall([wall], normal, UnitManager.MmToFoot(limit), limit));
        Assert.Null(RoomHoleGridReach.FarOwnWall([wall], normal, -UnitManager.MmToFoot(limit), limit));
        Assert.Equal(wall, RoomHoleGridReach.FarOwnWall([wall], normal, UnitManager.MmToFoot(limit + 1), limit)?.Wall);
    }

    [Fact]
    public void EveryOwnParallelWallHolds()
    {
        double limit = DimensionThresholds.SameShiftWallAxisMm;
        RoomHoleGridReach.Axis near = HorizontalWall(0);
        RoomHoleGridReach.Axis opposite = HorizontalWall(UnitManager.MmToFoot(limit + 500));

        Assert.Equal(opposite, RoomHoleGridReach.FarOwnWall([near, opposite], Line().ShiftNormal, 0, limit)?.Wall);
    }

    [Fact]
    public void PerpendicularOwnWallDoesNotHold()
    {
        RoomHoleGridReach.Axis end = VerticalAxis(x: 1000);

        Assert.Null(RoomHoleGridReach.FarOwnWall([end], Line().ShiftNormal, 500, DimensionThresholds.SameShiftWallAxisMm));
        Assert.Null(RoomHoleGridReach.FarOwnWall([], Line().ShiftNormal, 500, DimensionThresholds.SameShiftWallAxisMm));
    }

    [Fact]
    public void OppositeShiftStopsCloserToOwnWall()
    {
        RoomHoleGridReach.Axis wall = HorizontalWall(0);
        XYZ normal = Line().ShiftNormal;
        double same = UnitManager.MmToFoot(DimensionThresholds.SameShiftWallAxisMm);

        Assert.Null(RoomHoleGridReach.FarOwnWall([wall], normal, same, DimensionThresholds.SameShiftWallAxisMm));
        Assert.Equal(wall, RoomHoleGridReach.FarOwnWall([wall], normal, same, DimensionThresholds.OppositeShiftWallAxisMm)?.Wall);
    }

    [Fact]
    public void PerpShiftPastParallelWallAxisIsForbidden()
    {
        RoomLineCornerJoin.AxisSpan line = Line();
        RoomHoleGridReach.Axis wall = HorizontalWall(0);
        double limit = UnitManager.MmToFoot(DimensionThresholds.ParallelWallAxisMm);
        double? found = RoomHoleGridReach.NearestParallelAxisPerp(line, [wall]);
        Assert.NotNull(found);
        double axis = found.Value;

        Assert.True(RoomHoleGridReach.WithinWallAxis(Math.Abs(limit - axis)));
        Assert.False(RoomHoleGridReach.WithinWallAxis(Math.Abs(limit + UnitManager.MmToFoot(1) - axis)));
    }

    [Fact]
    public void ShiftIsFreeWhenParallelWallDoesNotOverlap()
    {
        RoomHoleGridReach.Axis far = new(new XYZ(100, 0, 0), new XYZ(1, 0, 0), 10, 0.1);
        Assert.Null(RoomHoleGridReach.NearestParallelAxisPerp(Line(), [far]));
    }

    [Fact]
    public void NegativeDirectionStillUsesWallAxis()
    {
        var line = new RoomLineCornerJoin.AxisSpan(new XYZ(-1, 0, 0), new XYZ(0, -1, 0), 0, 10, 0);
        RoomHoleGridReach.Axis wall = new(new XYZ(-20, 0, 0), new XYZ(1, 0, 0), 40, 0.1);
        double limit = UnitManager.MmToFoot(DimensionThresholds.ParallelWallAxisMm);
        double? found = RoomHoleGridReach.NearestParallelAxisPerp(line, [wall]);
        Assert.NotNull(found);
        double axis = found.Value;

        Assert.True(RoomHoleGridReach.WithinWallAxis(Math.Abs(limit - axis)));
        Assert.False(RoomHoleGridReach.WithinWallAxis(Math.Abs(limit + UnitManager.MmToFoot(1) - axis)));
    }

    [Fact]
    public void CloserWallWithoutOverlapLosesToFartherOverlap()
    {
        RoomHoleGridReach.Axis beside = new(new XYZ(100, 0, 0), new XYZ(1, 0, 0), 10, 0.1);
        RoomHoleGridReach.Axis under = new(new XYZ(-10, 5, 0), new XYZ(1, 0, 0), 40, 0.1);
        Assert.Equal(5, RoomHoleGridReach.NearestParallelAxisPerp(Line(), [beside, under]));
    }

    [Fact]
    public void NestedWallIsTheCloserParallelInsideTheLine()
    {
        double alongMax = UnitManager.MmToFoot(3000);
        var inside = new RoomHoleGridReach.Axis(
            new XYZ(UnitManager.MmToFoot(500), UnitManager.MmToFoot(400), 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(2000), 0, 7);
        var sticking = new RoomHoleGridReach.Axis(
            new XYZ(UnitManager.MmToFoot(-2000), UnitManager.MmToFoot(100), 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(8000), 0, 9);
        RoomHoleGridReach.Axis end = VerticalAxis(UnitManager.MmToFoot(1500), hostId: 3);

        (RoomHoleGridReach.Axis Wall, double Gap)? found = RoomHoleGridReach.NearestNestedWall(
            Line(alongMax: alongMax), [sticking, end, inside]);

        Assert.Equal(7, found?.Wall.HostId);
        Assert.Equal(400, UnitManager.FootToWholeMm(found!.Value.Gap));
    }

    [Fact]
    public void WallPastCollinearGapIsNotNested()
    {
        double alongMax = UnitManager.MmToFoot(3000);
        double past = UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm + 1);
        var wall = new RoomHoleGridReach.Axis(new XYZ(-past, 1, 0), new XYZ(1, 0, 0), alongMax + (2 * past), 0, 7);

        Assert.Null(RoomHoleGridReach.NearestNestedWall(Line(alongMax: alongMax), [wall]));
    }

    [Fact]
    public void WallAtCollinearGapIsNested()
    {
        double alongMax = UnitManager.MmToFoot(3000);
        double gap = UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);
        var wall = new RoomHoleGridReach.Axis(new XYZ(alongMax + gap, 1, 0), new XYZ(-1, 0, 0), alongMax + (2 * gap), 0, 7);

        Assert.Equal(7, RoomHoleGridReach.NearestNestedWall(Line(alongMax: alongMax), [wall])?.Wall.HostId);
    }

    [Fact]
    public void NestedWallAlreadyNearerStaysWhenShiftDoesNotApproach()
    {
        double alongMax = UnitManager.MmToFoot(3000);
        RoomLineCornerJoin.AxisSpan axis = Line(alongMax: alongMax, perpOffset: UnitManager.MmToFoot(100));
        RoomHoleGridReach.Axis wall = NestedWall(40);

        Assert.Null(RoomHoleGridReach.BlockingNestedWall(axis, 0, UnitManager.MmToFoot(200), [wall], 500));
    }

    [Fact]
    public void NestedWallBlocksWhenShiftGetsCloserThanBefore()
    {
        double alongMax = UnitManager.MmToFoot(3000);
        RoomLineCornerJoin.AxisSpan axis = Line(alongMax: alongMax, perpOffset: UnitManager.MmToFoot(20));
        RoomHoleGridReach.Axis wall = NestedWall(40);

        RoomHoleGridReach.NestedWallBlock? block = RoomHoleGridReach.BlockingNestedWall(
            axis, 0, UnitManager.MmToFoot(200), [wall], 500);

        Assert.Equal(7, block?.Wall.HostId);
        Assert.Equal(40, block?.BoundMm);
        Assert.Equal(20, UnitManager.FootToWholeMm(block!.Value.Gap));
    }

    [Fact]
    public void NestedWallAtPreviousGapIsAllowed()
    {
        double alongMax = UnitManager.MmToFoot(3000);
        RoomHoleGridReach.Axis wall = NestedWall(40);

        Assert.Null(RoomHoleGridReach.BlockingNestedWall(Line(alongMax: alongMax), 0, UnitManager.MmToFoot(200), [wall], 500));
    }

    [Fact]
    public void NestedWallOutsideTheOldBandStillBlocksInsideTheLimit()
    {
        double alongMax = UnitManager.MmToFoot(3000);
        RoomLineCornerJoin.AxisSpan axis = Line(alongMax: alongMax, perpOffset: UnitManager.MmToFoot(400));
        RoomHoleGridReach.Axis wall = NestedWall(800);

        RoomHoleGridReach.NestedWallBlock? block = RoomHoleGridReach.BlockingNestedWall(
            axis, 0, UnitManager.MmToFoot(100), [wall], 500);

        Assert.Equal(7, block?.Wall.HostId);
        Assert.Equal(500, block?.BoundMm);
    }

    private static RoomHoleGridReach.Axis NestedWall(double perpMm) =>
        new(
            new XYZ(UnitManager.MmToFoot(500), UnitManager.MmToFoot(perpMm), 0),
            new XYZ(1, 0, 0),
            UnitManager.MmToFoot(2000),
            0,
            7);

    private static RoomHoleGridReach.Axis HorizontalWall(double y, double halfWidth = 0) =>
        new(new XYZ(-10, y, 0), new XYZ(1, 0, 0), 40, halfWidth);
}
