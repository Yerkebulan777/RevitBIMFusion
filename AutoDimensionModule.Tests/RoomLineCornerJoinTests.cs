using AutoDimensionModule.Services;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RoomLineCornerJoinTests
{
    private const double MaxJoin = 1.0;
    private const double ParallelEpsilon = 1e-9;

    [Fact]
    public void TryExtendToCornerClosesGappedL()
    {
        RoomLineCornerJoin.AxisSpan horizontal = Horizontal(alongMin: 0.4, alongMax: 10.0, y: 0);
        RoomLineCornerJoin.AxisSpan vertical = Vertical(alongMin: 0.3, alongMax: 10.0, x: 0);

        Assert.True(RoomLineCornerJoin.TryExtendToCorner(
            horizontal, vertical, MaxJoin, ParallelEpsilon,
            out RoomLineCornerJoin.AxisSpan joinedH, out RoomLineCornerJoin.AxisSpan joinedV, out _));

        Assert.Equal(0.0, joinedH.AlongMin, 6);
        Assert.Equal(10.0, joinedH.AlongMax, 6);
        Assert.Equal(0.0, joinedV.AlongMin, 6);
        Assert.Equal(10.0, joinedV.AlongMax, 6);
    }

    [Fact]
    public void TryExtendToCornerSkipsAlreadyClosedCorner()
    {
        // Обе линии проходят через пересечение (0,0) — на конце каждой. gap==0 для обеих →
        // перекрестье/полный стык, не угол.
        RoomLineCornerJoin.AxisSpan horizontal = Horizontal(alongMin: 0, alongMax: 10.0, y: 0);
        RoomLineCornerJoin.AxisSpan vertical = Vertical(alongMin: 0, alongMax: 10.0, x: 0);

        Assert.False(RoomLineCornerJoin.TryExtendToCorner(
            horizontal, vertical, MaxJoin, ParallelEpsilon,
            out _, out _, out _));
    }

    [Fact]
    public void TryExtendToCornerClosesWhenOneEndAlreadyAtHit()
    {
        // Длинная доходит до угла (alongMin=0 == hit), короткая не доходит (gap 0.4) → Г, замыкается.
        RoomLineCornerJoin.AxisSpan atHit = Horizontal(alongMin: 0, alongMax: 10.0, y: 0);
        RoomLineCornerJoin.AxisSpan short_ = Vertical(alongMin: 0.4, alongMax: 5.0, x: 0);

        Assert.True(RoomLineCornerJoin.TryExtendToCorner(
            atHit, short_, MaxJoin, ParallelEpsilon,
            out RoomLineCornerJoin.AxisSpan joinedAt, out RoomLineCornerJoin.AxisSpan joinedShort, out _));
        Assert.Equal(0.0, joinedShort.AlongMin, 6);
    }

    [Fact]
    public void TryExtendToCornerSkipsTrueTJoint()
    {
        // Обе линии проходят через пересечение строго внутри своих along-интервалов → Т, отказ.
        // hit (0,0) внутри [−5,10] обеих линий.
        RoomLineCornerJoin.AxisSpan horizontal = Horizontal(alongMin: -5.0, alongMax: 10.0, y: 0);
        RoomLineCornerJoin.AxisSpan vertical = Vertical(alongMin: -5.0, alongMax: 10.0, x: 0);

        Assert.False(RoomLineCornerJoin.TryExtendToCorner(
            horizontal, vertical, MaxJoin, ParallelEpsilon,
            out _, out _, out _));
    }

    [Fact]
    public void TryExtendToCornerSkipsParallelLines()
    {
        RoomLineCornerJoin.AxisSpan left = Horizontal(alongMin: 0, alongMax: 10.0, y: 0);
        RoomLineCornerJoin.AxisSpan right = Horizontal(alongMin: 0, alongMax: 10.0, y: 0.5);

        Assert.False(RoomLineCornerJoin.TryExtendToCorner(
            left, right, MaxJoin, ParallelEpsilon,
            out _, out _, out _));
    }

    [Fact]
    public void TryExtendToCornerSkipsGapLargerThanMaxJoin()
    {
        RoomLineCornerJoin.AxisSpan horizontal = Horizontal(alongMin: 5.0, alongMax: 10.0, y: 0);
        RoomLineCornerJoin.AxisSpan vertical = Vertical(alongMin: 5.0, alongMax: 10.0, x: 0);

        Assert.False(RoomLineCornerJoin.TryExtendToCorner(
            horizontal, vertical, MaxJoin, ParallelEpsilon,
            out _, out _, out _));
    }

    [Fact]
    public void TryExtendToCornerClosesStubAtPerpendicularThrough()
    {
        // Короткая (stub) за концом до угла, через-линия проходит через угол → Г, замыкается.
        // Раньше это считалось Т-стыком; теперь короткая дотягивается (gap ≤ maxJoin).
        RoomLineCornerJoin.AxisSpan stub = Horizontal(alongMin: 0.4, alongMax: 2.0, y: 0);
        RoomLineCornerJoin.AxisSpan through = Vertical(alongMin: -5.0, alongMax: 10.0, x: 0);

        Assert.True(RoomLineCornerJoin.TryExtendToCorner(
            stub, through, MaxJoin, ParallelEpsilon,
            out RoomLineCornerJoin.AxisSpan joinedStub, out _, out _));
        Assert.Equal(0.0, joinedStub.AlongMin, 6);
    }

    [Fact]
    public void IsNearCornerDetectsStubInTheGap()
    {
        var corner = new TopologyPoint(0, 0);
        var stubMid = new TopologyPoint(0.15, 0.15);

        Assert.True(RoomLineCornerJoin.IsNearCorner(stubMid, corner, MaxJoin));
        Assert.False(RoomLineCornerJoin.IsNearCorner(new TopologyPoint(5, 5), corner, MaxJoin));
    }

    private static RoomLineCornerJoin.AxisSpan Horizontal(double alongMin, double alongMax, double y) =>
        new(new TopologyPoint(1, 0), new TopologyPoint(0, 1), alongMin, alongMax, y);

    private static RoomLineCornerJoin.AxisSpan Vertical(double alongMin, double alongMax, double x) =>
        new(new TopologyPoint(0, 1), new TopologyPoint(1, 0), alongMin, alongMax, x);
}
