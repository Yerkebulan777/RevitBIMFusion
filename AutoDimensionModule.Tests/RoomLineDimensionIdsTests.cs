using AutoDimensionModule.Services;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

// Уникальные Id на стадии 07: BoundId ∪ стены, чья ось строго перпендикулярно пересекает финальную линию
// (включая концы), ∪ BoundId перпендикулярных finish-сегментов на концах текущих. Линия — вдоль X,
// интервал [0, 10], perp-строка y = 0.
public class RoomLineDimensionIdsTests
{
    private static RoomLineCornerJoin.AxisSpan Line(double alongMin = 0, double alongMax = 10, double perpOffset = 0) =>
        new(new TopologyPoint(1, 0), new TopologyPoint(0, 1), alongMin, alongMax, perpOffset);

    private static RoomLineDimensionIds.WallAxis VerticalWall(long id, double x, double yStart = -20, double length = 40) =>
        new(new TopologyPoint(x, yStart), new TopologyPoint(0, 1), length, id);

    private static RoomLineDimensionIds.BoundSegment Horz(long id, double x0 = 0, double x1 = 10, double y = 0) =>
        new(new TopologyPoint(x0, y), new TopologyPoint(x1, y), id);

    private static RoomLineDimensionIds.BoundSegment Vert(long id, double x, double y0, double y1) =>
        new(new TopologyPoint(x, y0), new TopologyPoint(x, y1), id);

    private static IReadOnlyList<long> Collect(
        RoomLineCornerJoin.AxisSpan line,
        IReadOnlyList<long> boundIds,
        IReadOnlyList<RoomLineDimensionIds.WallAxis> walls)
    {
        var own = new RoomLineDimensionIds.BoundSegment[boundIds.Count];
        for (int index = 0; index < boundIds.Count; index++)
        {
            own[index] = Horz(boundIds[index]);
        }

        return RoomLineDimensionIds.Collect(line, walls, own, []);
    }

    [Fact]
    public void BoundIdsAreKeptWithoutWalls()
    {
        IReadOnlyList<long> ids = Collect(Line(), [10, 3, 10], []);

        Assert.Equal([3L, 10L], ids);
    }

    [Fact]
    public void CrossingPerpendicularWallIsAdded()
    {
        IReadOnlyList<long> ids = Collect(Line(), [1], [VerticalWall(2, x: 5)]);

        Assert.Equal([1L, 2L], ids);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public void EndpointWallIsIncluded(double x)
    {
        IReadOnlyList<long> ids = Collect(Line(), [], [VerticalWall(4, x)]);

        Assert.Equal([4L], ids);
    }

    [Fact]
    public void SameIdFromBoundAndCrossingStaysOnce()
    {
        IReadOnlyList<long> ids = Collect(Line(), [7], [VerticalWall(7, x: 5)]);

        Assert.Equal([7L], ids);
    }

    [Fact]
    public void TessellatedPiecesOfSameWallDedup()
    {
        IReadOnlyList<long> ids = Collect(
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

        IReadOnlyList<long> ids = Collect(Line(), [1], [skew]);

        Assert.Equal([1L], ids);
    }

    [Fact]
    public void ParallelWallIsNotAddedAsCrossing()
    {
        var parallel = new RoomLineDimensionIds.WallAxis(new TopologyPoint(0, 2), new TopologyPoint(1, 0), 10, 11);

        IReadOnlyList<long> ids = Collect(Line(), [1], [parallel]);

        Assert.Equal([1L], ids);
    }

    [Fact]
    public void ShortAxisMissingTheLineIsNotAdded()
    {
        IReadOnlyList<long> ids = Collect(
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
        IReadOnlyList<long> ids = Collect(Line(), [], [VerticalWall(13, x)]);

        Assert.Empty(ids);
    }

    [Fact]
    public void OffsetLineHitsWallOnItsOwnRow()
    {
        IReadOnlyList<long> ids = Collect(
            Line(perpOffset: 2),
            [],
            [VerticalWall(14, x: 5)]);

        Assert.Equal([14L], ids);
    }

    [Fact]
    public void PerpendicularFinishNeighborAtEndIsAdded()
    {
        RoomLineDimensionIds.BoundSegment own = Horz(1);
        RoomLineDimensionIds.BoundSegment neighbor = Vert(2, x: 0, y0: 0, y1: 5);

        IReadOnlyList<long> ids = RoomLineDimensionIds.Collect(Line(), [], [own], [own, neighbor]);

        Assert.Equal([1L, 2L], ids);
    }

    [Fact]
    public void PerpendicularFinishNeighborAtFarEndIsAdded()
    {
        RoomLineDimensionIds.BoundSegment own = Horz(1);
        RoomLineDimensionIds.BoundSegment neighbor = Vert(3, x: 10, y0: 5, y1: 0);

        IReadOnlyList<long> ids = RoomLineDimensionIds.Collect(Line(), [], [own], [neighbor]);

        Assert.Equal([1L, 3L], ids);
    }

    [Fact]
    public void PerpendicularNeighborBeyondWallAxisStillAdded()
    {
        RoomLineDimensionIds.BoundSegment own = Horz(1);
        RoomLineDimensionIds.BoundSegment neighbor = Vert(15, x: 0, y0: 0, y1: 8);

        IReadOnlyList<long> ids = RoomLineDimensionIds.Collect(
            Line(),
            [VerticalWall(15, x: -2)],
            [own],
            [neighbor]);

        Assert.Equal([1L, 15L], ids);
    }

    [Fact]
    public void ParallelFinishNeighborAtEndIsNotAdded()
    {
        RoomLineDimensionIds.BoundSegment own = Horz(1);
        RoomLineDimensionIds.BoundSegment neighbor = Horz(4, x0: 10, x1: 16);

        IReadOnlyList<long> ids = RoomLineDimensionIds.Collect(Line(), [], [own], [neighbor]);

        Assert.Equal([1L], ids);
    }

    [Fact]
    public void PerpendicularFinishAwayFromEndsIsNotAdded()
    {
        RoomLineDimensionIds.BoundSegment own = Horz(1);
        RoomLineDimensionIds.BoundSegment neighbor = Vert(6, x: 5, y0: 1, y1: 6);

        IReadOnlyList<long> ids = RoomLineDimensionIds.Collect(Line(), [], [own], [neighbor]);

        Assert.Equal([1L], ids);
    }

    [Fact]
    public void PerpendicularNeighborAtInternalSegmentJointIsAdded()
    {
        RoomLineDimensionIds.BoundSegment left = Horz(1, x0: 0, x1: 5);
        RoomLineDimensionIds.BoundSegment right = Horz(8, x0: 5, x1: 10);
        RoomLineDimensionIds.BoundSegment tee = Vert(9, x: 5, y0: 0, y1: 4);

        IReadOnlyList<long> ids = RoomLineDimensionIds.Collect(Line(), [], [left, right], [tee]);

        Assert.Equal([1L, 8L, 9L], ids);
    }

    [Fact]
    public void PerpendicularThroughWallAtSegmentEndIsAdded()
    {
        RoomLineDimensionIds.BoundSegment left = Horz(1, x0: 0, x1: 5);
        RoomLineDimensionIds.BoundSegment right = Horz(8, x0: 5, x1: 10);
        RoomLineDimensionIds.BoundSegment through = Vert(9, x: 5, y0: -2, y1: 4);

        IReadOnlyList<long> ids = RoomLineDimensionIds.Collect(Line(), [], [left, right], [through]);

        Assert.Equal([1L, 8L, 9L], ids);
    }

    [Fact]
    public void ZeroLengthNeighborIsSkipped()
    {
        RoomLineDimensionIds.BoundSegment own = Horz(1);
        var neighbor = new RoomLineDimensionIds.BoundSegment(new TopologyPoint(0, 0), new TopologyPoint(0, 0), 11);

        IReadOnlyList<long> ids = RoomLineDimensionIds.Collect(Line(), [], [own], [neighbor]);

        Assert.Equal([1L], ids);
    }

    [Fact]
    public void PerpendicularNeighborThroughEndIsAdded()
    {
        RoomLineDimensionIds.BoundSegment own = Horz(1);
        RoomLineDimensionIds.BoundSegment neighbor = Vert(18, x: 0, y0: -5, y1: 5);

        IReadOnlyList<long> ids = RoomLineDimensionIds.Collect(Line(), [], [own], [neighbor]);

        Assert.Equal([1L, 18L], ids);
    }

    [Fact]
    public void PerpendicularNeighborWithinConnectedGapIsAdded()
    {
        RoomLineDimensionIds.BoundSegment own = Horz(1);
        // 0.4 мм < 0.5 мм (IFC «уже соединено»), концы не совпадают точно.
        RoomLineDimensionIds.BoundSegment neighbor = Vert(16, x: 0, y0: 0.4 / 304.8, y1: 5);

        IReadOnlyList<long> ids = RoomLineDimensionIds.Collect(Line(), [], [own], [neighbor]);

        Assert.Equal([1L, 16L], ids);
    }

    [Fact]
    public void PerpendicularNeighborBeyondConnectedGapIsNotAdded()
    {
        RoomLineDimensionIds.BoundSegment own = Horz(1);
        RoomLineDimensionIds.BoundSegment neighbor = Vert(17, x: 0, y0: 1.0 / 304.8, y1: 5);

        IReadOnlyList<long> ids = RoomLineDimensionIds.Collect(Line(), [], [own], [neighbor]);

        Assert.Equal([1L], ids);
    }
}
