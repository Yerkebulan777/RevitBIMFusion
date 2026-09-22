using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

// Правила дотяга конца линии RoomHole (шаги 5 и 7, RoomHoleGridReach). Линия дыры — вдоль X,
// интервал [0, 10] на своей perp-строке; Max-конец — x = 10, луч наружу +X, Min-конец — −X.
// Вертикальная ось — строго перпендикулярная цель, halfWidth — полутолщина стены.
public class RoomHoleGridReachTests
{
    private const double GridPriority = 3.0;

    private static RoomLineCornerJoin.AxisSpan Line(double alongMin = 0, double alongMax = 10, double perpOffset = 0) =>
        new(new XYZ(1, 0, 0), new XYZ(0, 1, 0), alongMin, alongMax, perpOffset);

    private static RoomHoleGridReach.Axis VerticalAxis(double x, double halfWidth = 0) =>
        new(new XYZ(x, -20, 0), new XYZ(0, 1, 0), 40, halfWidth);

    private static RoomHoleGridReach.Reach MaxEndReach(RoomHoleGridReach.HoleTargets targets) =>
        RoomHoleGridReach.ResolveReach(Line(), Line().AlongMax, Line().Direction, targets, GridPriority);

    [Fact]
    public void GridWithinPriorityBeatsNearerWall()
    {
        // Grid на 2.0 от конца (в пределах порога), грань стены на 0.95: тянем к Grid, не к стене.
        RoomHoleGridReach.HoleTargets targets = new([VerticalAxis(12)], [VerticalAxis(11, halfWidth: 0.05)]);

        RoomHoleGridReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(2.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Grid, reach.Target);
    }

    [Fact]
    public void WallWinsWhenGridBeyondPriorityAndNearer()
    {
        // Grid на 5.0 (дальше порога 3.0), грань стены на 2.0 ближе Grid → стена.
        RoomHoleGridReach.HoleTargets targets = new([VerticalAxis(15)], [VerticalAxis(12)]);

        RoomHoleGridReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(2.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Wall, reach.Target);
    }

    [Fact]
    public void GridWinsWhenWallFartherThanGrid()
    {
        // Обе цели дальше порога, стена (7.0) дальше Grid (5.0) → привязка к оси.
        RoomHoleGridReach.HoleTargets targets = new([VerticalAxis(15)], [VerticalAxis(17)]);

        RoomHoleGridReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(5.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Grid, reach.Target);
    }

    [Fact]
    public void WallUsedWhenNoGrid()
    {
        // Grid по лучу нет → ближайшая грань стены (ось 12.4 − полутолщина 0.2 − конец 10).
        RoomHoleGridReach.HoleTargets targets = new([], [VerticalAxis(12.4, halfWidth: 0.2)]);

        RoomHoleGridReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(2.2, reach.Distance, 6);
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
    public void GridCloseToEndStillBinds()
    {
        // Прежний flush-случай (0.4 < 500 мм): теперь обычное попадание в пределы порога.
        RoomHoleGridReach.Reach reach = MaxEndReach(new RoomHoleGridReach.HoleTargets([VerticalAxis(10.4)], []));

        Assert.Equal(0.4, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Grid, reach.Target);
    }

    [Fact]
    public void MinEndRayGoesOpposite()
    {
        // Из Min-конца (луч −X) целью становится ось позади него, а не впереди лежащая.
        RoomLineCornerJoin.AxisSpan line = Line();
        RoomHoleGridReach.HoleTargets targets = new([VerticalAxis(-2), VerticalAxis(13)], []);

        RoomHoleGridReach.Reach reach = RoomHoleGridReach.ResolveReach(line, line.AlongMin, line.Direction.Negate(), targets, GridPriority);

        Assert.Equal(2.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Grid, reach.Target);
    }

    [Fact]
    public void GridBehindMaxEndNotHit()
    {
        // Оси позади Max-конца лучом +X не задеваются: цели на этом конце нет.
        RoomHoleGridReach.Reach reach = MaxEndReach(new RoomHoleGridReach.HoleTargets([VerticalAxis(-3)], []));

        Assert.Equal(0.0, reach.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.None, reach.Target);
    }

    [Fact]
    public void PerpOffsetLineMeasuresFromItsOwnRow()
    {
        // Линия на perp-строке y = 2: дистанция до оси считается от её конца (10, 2).
        RoomLineCornerJoin.AxisSpan line = Line(perpOffset: 2);

        RoomHoleGridReach.Reach reach = RoomHoleGridReach.ResolveReach(line, line.AlongMax, line.Direction, new RoomHoleGridReach.HoleTargets([VerticalAxis(12)], []), GridPriority);

        Assert.Equal(2.0, reach.Distance, 6);
    }

    [Fact]
    public void CrossingPerpendicularGridSuppressesExtension()
    {
        // Строго перпендикулярная Grid пересекает интервал линии (hit 5 внутри (0, 10)) → не дотягиваем.
        RoomLineCornerJoin.AxisSpan line = Line();

        Assert.True(RoomHoleGridReach.CrossesPerpendicularGrid(line, new RoomHoleGridReach.HoleTargets([VerticalAxis(5)], [])));
    }

    [Fact]
    public void ResolveEndsSkipsBothEndsWhenGridCrosses()
    {
        (RoomHoleGridReach.Reach min, RoomHoleGridReach.Reach max) = RoomHoleGridReach.ResolveEnds(
            Line(),
            new RoomHoleGridReach.HoleTargets([VerticalAxis(5), VerticalAxis(-2), VerticalAxis(12)], []),
            GridPriority);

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
            GridPriority);

        Assert.Equal(2.0, min.Distance, 6);
        Assert.Equal(2.0, max.Distance, 6);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Grid, min.Target);
        Assert.Equal(RoomHoleGridReach.ReachTarget.Grid, max.Target);
    }

    [Theory]
    [InlineData(12)] // впереди Max-конца — цель дотяга, не пересечение
    [InlineData(-4)] // позади Min-конца — цель Min-конца
    [InlineData(0)] // через Min-конец — конец уже на оси, не пересечение интервала
    [InlineData(10)] // через Max-конец — то же
    public void GridOutsideIntervalDoesNotCross(double gridX)
    {
        RoomLineCornerJoin.AxisSpan line = Line();

        Assert.False(RoomHoleGridReach.CrossesPerpendicularGrid(line, new RoomHoleGridReach.HoleTargets([VerticalAxis(gridX)], [])));
    }

    [Fact]
    public void SkewAxisIsNotPerpendicularTarget()
    {
        // Ось под 45° не строго перпендикулярна лучу — не цель и не пересечение.
        var skew = new RoomHoleGridReach.Axis(new XYZ(5, -20, 0), new XYZ(0.7071067811865476, 0.7071067811865476, 0), 40, 0);
        RoomHoleGridReach.HoleTargets targets = new([skew], [skew]);
        RoomLineCornerJoin.AxisSpan line = Line();

        RoomHoleGridReach.Reach reach = MaxEndReach(targets);

        Assert.Equal(0.0, reach.Distance, 6);
        Assert.False(RoomHoleGridReach.CrossesPerpendicularGrid(line, targets));
    }

    [Fact]
    public void ShortAxisMissingRayIsNotHit()
    {
        // Вертикальная ось x = 12 покрывает только y ∈ [5, 8] — луч с y = 0 проходит мимо.
        var shortAxis = new RoomHoleGridReach.Axis(new XYZ(12, 5, 0), new XYZ(0, 1, 0), 3, 0);

        RoomHoleGridReach.Reach reach = MaxEndReach(new RoomHoleGridReach.HoleTargets([shortAxis], []));

        Assert.Equal(0.0, reach.Distance, 6);
    }

    [Fact]
    public void AxisHitUsesWallAxisNotFace()
    {
        // Линия вдоль X, луч +Y из середины. Ось стены на y = 6, полутолщина 1 — зазор до оси, не до грани.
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
        // 6 футов по перпендикуляру = 1828.8 мм → 1829.
        int gapMm = RoomHoleGridReach.AxisGapMm(Line(), [HorizontalWall(6, halfWidth: 1)]);

        Assert.Equal(1829, gapMm);
    }

    [Fact]
    public void AxisGapMmIsMaxWhenNoWall()
    {
        int gapMm = RoomHoleGridReach.AxisGapMm(Line(), []);

        Assert.Equal(int.MaxValue, gapMm);
    }

    private static RoomHoleGridReach.Axis HorizontalWall(double y, double halfWidth = 0) =>
        new(new XYZ(-10, y, 0), new XYZ(1, 0, 0), 40, halfWidth);
}
