using AutoDimensionModule.Services;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

// Уникальные Id на стадии 07: BoundId ∪ стены, чья ось строго перпендикулярно пересекает финальную линию
// (включая концы). Линия — вдоль X, интервал [0, 10], perp-строка y = 0.
public class RoomLineDimensionIdsTests
{
    private static RoomLineCornerJoin.AxisSpan Line(double alongMin = 0, double alongMax = 10, double perpOffset = 0) =>
        new(new TopologyPoint(1, 0), new TopologyPoint(0, 1), alongMin, alongMax, perpOffset);

    private static RoomLineDimensionIds.WallAxis VerticalWall(long id, double x, double yStart = -20, double length = 40) =>
        new(new TopologyPoint(x, yStart), new TopologyPoint(0, 1), length, id);

    [Fact]
    public void BoundIdsAreKeptWithoutWalls()
    {
        IReadOnlyList<long> ids = RoomLineDimensionIds.Collect(Line(), [10, 3, 10], []);

        Assert.Equal([3L, 10L], ids);
    }

    [Fact]
    public void CrossingPerpendicularWallIsAdded()
    {
        IReadOnlyList<long> ids = RoomLineDimensionIds.Collect(Line(), [1], [VerticalWall(2, x: 5)]);

        Assert.Equal([1L, 2L], ids);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public void EndpointWallIsIncluded(double x)
    {
        IReadOnlyList<long> ids = RoomLineDimensionIds.Collect(Line(), [], [VerticalWall(4, x)]);

        Assert.Equal([4L], ids);
    }

    [Fact]
    public void SameIdFromBoundAndCrossingStaysOnce()
    {
        IReadOnlyList<long> ids = RoomLineDimensionIds.Collect(Line(), [7], [VerticalWall(7, x: 5)]);

        Assert.Equal([7L], ids);
    }

    [Fact]
    public void TessellatedPiecesOfSameWallDedup()
    {
        IReadOnlyList<long> ids = RoomLineDimensionIds.Collect(
            Line(),
            [],
            [VerticalWall(8, x: 3, yStart: -20, length: 20), VerticalWall(8, x: 3, yStart: 0, length: 20)]);

        Assert.Equal([8L], ids);
    }

    [Fact]
    public void SkewWallIsNotAdded()
    {
        var skew = new RoomLineDimensionIds.WallAxis(
            new TopologyPoint(5, -20),
            new TopologyPoint(0.7071067811865476, 0.7071067811865476),
            40,
            9);

        IReadOnlyList<long> ids = RoomLineDimensionIds.Collect(Line(), [1], [skew]);

        Assert.Equal([1L], ids);
    }

    [Fact]
    public void ParallelWallIsNotAddedAsCrossing()
    {
        var parallel = new RoomLineDimensionIds.WallAxis(new TopologyPoint(0, 2), new TopologyPoint(1, 0), 10, 11);

        IReadOnlyList<long> ids = RoomLineDimensionIds.Collect(Line(), [1], [parallel]);

        Assert.Equal([1L], ids);
    }

    [Fact]
    public void ShortAxisMissingTheLineIsNotAdded()
    {
        IReadOnlyList<long> ids = RoomLineDimensionIds.Collect(
            Line(),
            [],
            [VerticalWall(12, x: 5, yStart: 5, length: 3)]);

        Assert.Empty(ids);
    }

    [Theory]
    [InlineData(12)]
    [InlineData(-2)]
    public void WallBeyondEndsIsNotAdded(double x)
    {
        IReadOnlyList<long> ids = RoomLineDimensionIds.Collect(Line(), [], [VerticalWall(13, x)]);

        Assert.Empty(ids);
    }

    [Fact]
    public void OffsetLineHitsWallOnItsOwnRow()
    {
        IReadOnlyList<long> ids = RoomLineDimensionIds.Collect(
            Line(perpOffset: 2),
            [],
            [VerticalWall(14, x: 5)]);

        Assert.Equal([14L], ids);
    }
}
