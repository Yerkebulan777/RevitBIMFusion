using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

// Уникальные Id периметральной линии: старый сбор BoundId ∪ оси вдоль остаётся;
// Outline-полоса дополняет любое пересечение bbox вокруг всей линии. SortedSet — без дублей.
// Линия — вдоль X, интервал [0, 10], perp-строка y = 0.
public class PerimeterLineDimensionIdsTests
{
    private const double MaxPerp = 0.5;

    private static RoomLineCornerJoin.AxisSpan Line(double alongMin = 0, double alongMax = 10, double perpOffset = 0) =>
        new(new TopologyPoint(1, 0), new TopologyPoint(0, 1), alongMin, alongMax, perpOffset);

    private static PerimeterLineDimensionIds.SourceAxis Horizontal(
        long id,
        double xStart = 0,
        double y = 0,
        double length = 4,
        bool reverse = false)
    {
        TopologyPoint start = reverse ? new TopologyPoint(xStart + length, y) : new TopologyPoint(xStart, y);
        TopologyPoint direction = reverse ? new TopologyPoint(-1, 0) : new TopologyPoint(1, 0);
        return new(start, direction, length, id);
    }

    private static IReadOnlyList<long> Collect(
        RoomLineCornerJoin.AxisSpan line,
        IReadOnlyList<long> boundIds,
        params PerimeterLineDimensionIds.SourceAxis[] sources) =>
        PerimeterLineDimensionIds.Collect(line, boundIds, sources, MaxPerp);

    [Fact]
    public void BoundIdsAreKeptWithoutSources()
    {
        IReadOnlyList<long> ids = Collect(Line(), [10, 3, 10]);

        Assert.Equal([3L, 10L], ids);
    }

    [Fact]
    public void ZeroBoundIdIsSkipped()
    {
        IReadOnlyList<long> ids = Collect(Line(), [0]);

        Assert.Empty(ids);
    }

    [Fact]
    public void CollinearOverlappingWallIsAdded()
    {
        IReadOnlyList<long> ids = Collect(Line(), [1], Horizontal(2, xStart: 3, length: 4));

        Assert.Equal([1L, 2L], ids);
    }

    [Fact]
    public void ReverseDirectionCollinearIsAdded()
    {
        IReadOnlyList<long> ids = Collect(Line(), [], Horizontal(5, xStart: 2, length: 3, reverse: true));

        Assert.Equal([5L], ids);
    }

    [Fact]
    public void ColumnInTheMiddleOfFacadeIsAdded()
    {
        IReadOnlyList<long> ids = Collect(Line(), [1], Horizontal(8, xStart: 4.5, length: 1));

        Assert.Equal([1L, 8L], ids);
    }

    [Fact]
    public void ZeroLengthSourceIsSkipped()
    {
        IReadOnlyList<long> ids = Collect(Line(), [], Horizontal(4, xStart: 5, length: 0));

        Assert.Empty(ids);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(9.5)]
    public void EndpointOverlapIsIncluded(double xStart)
    {
        IReadOnlyList<long> ids = Collect(Line(), [], Horizontal(4, xStart, length: 0.5));

        Assert.Equal([4L], ids);
    }

    [Fact]
    public void SameIdFromBoundAndAlongStaysOnce()
    {
        IReadOnlyList<long> ids = Collect(Line(), [7], Horizontal(7, xStart: 1, length: 8));

        Assert.Equal([7L], ids);
    }

    [Fact]
    public void TessellatedPiecesOfSameWallDedup()
    {
        IReadOnlyList<long> ids = Collect(
            Line(),
            [],
            Horizontal(8, xStart: 0, length: 5),
            Horizontal(8, xStart: 5, length: 5));

        Assert.Equal([8L], ids);
    }

    [Fact]
    public void PerpGapOverThresholdIsNotAdded()
    {
        IReadOnlyList<long> ids = Collect(Line(), [1], Horizontal(11, xStart: 2, y: 0.6, length: 4));

        Assert.Equal([1L], ids);
    }

    [Fact]
    public void PerpGapOnThresholdIsAdded()
    {
        IReadOnlyList<long> ids = Collect(Line(), [], Horizontal(12, xStart: 2, y: 0.5, length: 4));

        Assert.Equal([12L], ids);
    }

    [Fact]
    public void SkewWallIsNotAdded()
    {
        var skew = new PerimeterLineDimensionIds.SourceAxis(
            new TopologyPoint(2, 0),
            new TopologyPoint(0.7071067811865476, 0.7071067811865476),
            8,
            9);

        IReadOnlyList<long> ids = Collect(Line(), [1], skew);

        Assert.Equal([1L], ids);
    }

    [Fact]
    public void PerpendicularWallIsNotAdded()
    {
        var vertical = new PerimeterLineDimensionIds.SourceAxis(
            new TopologyPoint(5, -2),
            new TopologyPoint(0, 1),
            4,
            13);

        IReadOnlyList<long> ids = Collect(Line(), [1], vertical);

        Assert.Equal([1L], ids);
    }

    [Theory]
    [InlineData(11)]
    [InlineData(-3)]
    public void WallBeyondEndsIsNotAdded(double xStart)
    {
        IReadOnlyList<long> ids = Collect(Line(), [], Horizontal(14, xStart, length: 2));

        Assert.Empty(ids);
    }

    [Fact]
    public void OffsetLineStillMatchesSourcesOnAxis()
    {
        IReadOnlyList<long> ids = Collect(
            Line(perpOffset: 2),
            [],
            Horizontal(15, xStart: 2, y: 2, length: 4));

        Assert.Equal([15L], ids);
    }

    [Fact]
    public void OutlineMmIsOneHundredFiftyMm() =>
        Assert.Equal(150, DimensionThresholds.DimensionIdOutlineMm);

    [Fact]
    public void PerpendicularWallAtEndIsAddedByOutline()
    {
        var wall = new DimensionIdSearchHost(
            20,
            new PlanElementOutline(new TopologyPoint(10.2, -2), new TopologyPoint(10.4, 2)),
            [new TopologyPoint(0, 1)],
            IsWall: true);

        IReadOnlyList<long> ids = DimensionIdSearchHost.CollectOutlineIds(Line(), [wall], pad: 1);

        Assert.Equal([20L], ids);
    }

    [Fact]
    public void PerpendicularWallAtStartIsAddedByOutline()
    {
        var wall = new DimensionIdSearchHost(
            21,
            new PlanElementOutline(new TopologyPoint(-0.4, -2), new TopologyPoint(-0.2, 2)),
            [new TopologyPoint(0, 1)],
            IsWall: true);

        IReadOnlyList<long> ids = DimensionIdSearchHost.CollectOutlineIds(Line(), [wall], pad: 1);

        Assert.Equal([21L], ids);
    }

    [Fact]
    public void PerpendicularWallInTheMiddleIsAdded()
    {
        var wall = new DimensionIdSearchHost(
            22,
            new PlanElementOutline(new TopologyPoint(4.9, -2), new TopologyPoint(5.1, 2)),
            [new TopologyPoint(0, 1)],
            IsWall: true);

        IReadOnlyList<long> ids = DimensionIdSearchHost.CollectOutlineIds(Line(), [wall], pad: 1);

        Assert.Equal([22L], ids);
    }

    [Fact]
    public void ColumnAtEndIsAdded()
    {
        var column = new DimensionIdSearchHost(
            23,
            new PlanElementOutline(new TopologyPoint(10.2, -0.2), new TopologyPoint(10.6, 0.2)),
            [],
            IsWall: false);

        IReadOnlyList<long> ids = DimensionIdSearchHost.CollectOutlineIds(Line(), [column], pad: 1);

        Assert.Equal([23L], ids);
    }

    [Fact]
    public void ParallelWallAtEndIsAdded()
    {
        var wall = new DimensionIdSearchHost(
            24,
            new PlanElementOutline(new TopologyPoint(10, -0.1), new TopologyPoint(11, 0.1)),
            [new TopologyPoint(1, 0)],
            IsWall: true);

        IReadOnlyList<long> ids = DimensionIdSearchHost.CollectOutlineIds(Line(), [wall], pad: 1);

        Assert.Equal([24L], ids);
    }

    [Fact]
    public void SkewWallIntersectingOutlineIsAdded()
    {
        var wall = new DimensionIdSearchHost(
            26,
            new PlanElementOutline(new TopologyPoint(4, -1), new TopologyPoint(6, 1)),
            [new TopologyPoint(0.7071067811865476, 0.7071067811865476)],
            IsWall: true);

        IReadOnlyList<long> ids = DimensionIdSearchHost.CollectOutlineIds(Line(), [wall], pad: 1);

        Assert.Equal([26L], ids);
    }

    [Fact]
    public void DuplicateOutlineHostIdStaysOnce()
    {
        var first = new DimensionIdSearchHost(
            27,
            new PlanElementOutline(new TopologyPoint(4.9, -2), new TopologyPoint(5.1, 2)),
            [new TopologyPoint(0, 1)],
            IsWall: true);
        var second = first with { WallDirections = [new TopologyPoint(1, 0)] };

        IReadOnlyList<long> ids = DimensionIdSearchHost.CollectOutlineIds(Line(), [first, second], pad: 1);

        Assert.Equal([27L], ids);
    }

    [Fact]
    public void AlongIdsRemainWhenOutlineAddsPerpendicularWall()
    {
        var crossingWall = new DimensionIdSearchHost(
            20,
            new PlanElementOutline(new TopologyPoint(10.2, -2), new TopologyPoint(10.4, 2)),
            [new TopologyPoint(0, 1)],
            IsWall: true);

        IReadOnlyList<long> along = Collect(Line(), [1], Horizontal(2, xStart: 3, length: 4));
        IReadOnlyList<long> crossing = DimensionIdSearchHost.CollectOutlineIds(Line(), [crossingWall], pad: 1);
        var ids = new SortedSet<long>(along);
        foreach (long id in crossing)
        {
            _ = ids.Add(id);
        }

        Assert.Equal([1L, 2L, 20L], [.. ids]);
    }

    [Fact]
    public void ZeroPadYieldsNoOutlineIds()
    {
        var wall = new DimensionIdSearchHost(
            25,
            new PlanElementOutline(new TopologyPoint(10.2, -2), new TopologyPoint(10.4, 2)),
            [new TopologyPoint(0, 1)],
            IsWall: true);

        IReadOnlyList<long> ids = DimensionIdSearchHost.CollectOutlineIds(Line(), [wall], pad: 0);

        Assert.Empty(ids);
    }
}
