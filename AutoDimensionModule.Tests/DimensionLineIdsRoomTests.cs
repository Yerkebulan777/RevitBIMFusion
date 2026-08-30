using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

// уникальные Id на стадии 07: BoundId ∪ перпендикулярные finish-стыки на концах ∪
// любое пересечение bbox с временным Outline. SortedSet — без дублей.
// Линия — вдоль X, [0, 10], y = 0.
public class DimensionLineIdsRoomTests
{
    private const double Pad = 0.5;

    private static RoomLineCornerJoin.AxisSpan Line(double alongMin = 0, double alongMax = 10, double perpOffset = 0) =>
        new(new TopologyPoint(1, 0), new TopologyPoint(0, 1), alongMin, alongMax, perpOffset);

    private static DimensionIdSearchHost VerticalWall(long id, double x, double yMin, double yMax, double halfWidth = 0.1) =>
        new(
            id,
            new PlanElementOutline(new TopologyPoint(x - halfWidth, yMin), new TopologyPoint(x + halfWidth, yMax)),
            [new TopologyPoint(0, 1)],
            IsWall: true);

    private static DimensionIdSearchHost Column(long id, double x, double y, double half = 0.2) =>
        new(
            id,
            new PlanElementOutline(new TopologyPoint(x - half, y - half), new TopologyPoint(x + half, y + half)),
            [],
            IsWall: false);

    private static DimensionLineIds.BoundSegment Horz(long id, double x0 = 0, double x1 = 10, double y = 0) =>
        new(new TopologyPoint(x0, y), new TopologyPoint(x1, y), id);

    private static DimensionLineIds.BoundSegment Vert(long id, double x, double y0, double y1) =>
        new(new TopologyPoint(x, y0), new TopologyPoint(x, y1), id);

    private static IReadOnlyList<long> Collect(
        RoomLineCornerJoin.AxisSpan line,
        IReadOnlyList<long> boundIds,
        params DimensionIdSearchHost[] hosts)
    {
        var own = new DimensionLineIds.BoundSegment[boundIds.Count];
        for (int index = 0; index < boundIds.Count; index++)
        {
            own[index] = Horz(boundIds[index]);
        }

        return DimensionLineIds.CollectRoom(line, own, [], Pad, hosts.Length == 0 ? null : (span, p) => DimensionIdSearchHost.CollectOutlineIds(span, hosts, p));
    }

    [Fact]
    public void BoundIdsAreKeptWithoutHosts()
    {
        IReadOnlyList<long> ids = Collect(Line(), [10, 3, 10]);

        Assert.Equal([3L, 10L], ids);
    }

    [Fact]
    public void CrossingPerpendicularWallIsAdded()
    {
        IReadOnlyList<long> ids = Collect(Line(), [1], VerticalWall(2, x: 5, yMin: -20, yMax: 20));

        Assert.Equal([1L, 2L], ids);
    }

    [Fact]
    public void OutlinePaddingIsOneHundredFiftyMm() =>
        Assert.Equal(150, DimensionThresholds.DimensionIdOutlineMm);

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public void EndpointWallIsIncluded(double x)
    {
        IReadOnlyList<long> ids = Collect(Line(), [], VerticalWall(4, x, yMin: -20, yMax: 20));

        Assert.Equal([4L], ids);
    }

    [Fact]
    public void SameIdFromBoundAndCrossingStaysOnce()
    {
        IReadOnlyList<long> ids = Collect(Line(), [7], VerticalWall(7, x: 5, yMin: -20, yMax: 20));

        Assert.Equal([7L], ids);
    }

    [Fact]
    public void TessellatedPiecesOfSameWallDedup()
    {
        IReadOnlyList<long> ids = Collect(
            Line(),
            [],
            VerticalWall(8, x: 3, yMin: -20, yMax: 0),
            VerticalWall(8, x: 3, yMin: 0, yMax: 20));

        Assert.Equal([8L], ids);
    }

    [Fact]
    public void SkewWallIntersectingOutlineIsAdded()
    {
        var skew = new DimensionIdSearchHost(
            9,
            new PlanElementOutline(new TopologyPoint(4, -1), new TopologyPoint(6, 1)),
            [new TopologyPoint(0.7071067811865476, 0.7071067811865476)],
            IsWall: true);

        IReadOnlyList<long> ids = Collect(Line(), [1], skew);

        Assert.Equal([1L, 9L], ids);
    }

    [Fact]
    public void ParallelWallIntersectingOutlineIsAdded()
    {
        var parallel = new DimensionIdSearchHost(
            11,
            new PlanElementOutline(new TopologyPoint(0, -0.2), new TopologyPoint(10, 0.2)),
            [new TopologyPoint(1, 0)],
            IsWall: true);

        IReadOnlyList<long> ids = Collect(Line(), [1], parallel);

        Assert.Equal([1L, 11L], ids);
    }

    [Fact]
    public void WallBoxMissingTheOutlineIsNotAdded()
    {
        IReadOnlyList<long> ids = Collect(Line(), [], VerticalWall(12, x: 5, yMin: 5, yMax: 8));

        Assert.Empty(ids);
    }

    [Theory]
    [InlineData(12)]
    [InlineData(-2)]
    public void WallBeyondPadIsNotAdded(double x)
    {
        IReadOnlyList<long> ids = Collect(Line(), [], VerticalWall(13, x, yMin: -20, yMax: 20));

        Assert.Empty(ids);
    }

    [Fact]
    public void WallWithinEndPadIsAdded()
    {
        IReadOnlyList<long> ids = Collect(Line(), [], VerticalWall(14, x: 10.4, yMin: -1, yMax: 1));

        Assert.Equal([14L], ids);
    }

    [Fact]
    public void OffsetLineHitsWallOnItsOwnRow()
    {
        IReadOnlyList<long> ids = Collect(
            Line(perpOffset: 2),
            [],
            VerticalWall(15, x: 5, yMin: 1.6, yMax: 2.4));

        Assert.Equal([15L], ids);
    }

    [Fact]
    public void IntersectingColumnIsAdded()
    {
        IReadOnlyList<long> ids = Collect(Line(), [1], Column(20, x: 5, y: 0));

        Assert.Equal([1L, 20L], ids);
    }

    [Fact]
    public void ColumnOutsidePadIsNotAdded()
    {
        IReadOnlyList<long> ids = Collect(Line(), [1], Column(21, x: 5, y: 2));

        Assert.Equal([1L], ids);
    }

    [Fact]
    public void ColumnAtEndPadIsAdded()
    {
        IReadOnlyList<long> ids = Collect(Line(), [], Column(22, x: 10.3, y: 0, half: 0.2));

        Assert.Equal([22L], ids);
    }

    [Fact]
    public void ZeroIdHostIsSkipped()
    {
        IReadOnlyList<long> ids = Collect(Line(), [1], VerticalWall(0, x: 5, yMin: -20, yMax: 20));

        Assert.Equal([1L], ids);
    }

    [Fact]
    public void PerpendicularFinishNeighborAtEndIsAdded()
    {
        DimensionLineIds.BoundSegment own = Horz(1);
        DimensionLineIds.BoundSegment neighbor = Vert(2, x: 0, y0: 0, y1: 5);

        IReadOnlyList<long> ids = DimensionLineIds.CollectRoom(Line(), [own], [own, neighbor], Pad);

        Assert.Equal([1L, 2L], ids);
    }

    [Fact]
    public void PerpendicularFinishNeighborAtFarEndIsAdded()
    {
        DimensionLineIds.BoundSegment own = Horz(1);
        DimensionLineIds.BoundSegment neighbor = Vert(3, x: 10, y0: 5, y1: 0);

        IReadOnlyList<long> ids = DimensionLineIds.CollectRoom(Line(), [own], [neighbor], Pad);

        Assert.Equal([1L, 3L], ids);
    }

    [Fact]
    public void PerpendicularNeighborBeyondOutlineStillAdded()
    {
        DimensionLineIds.BoundSegment own = Horz(1);
        DimensionLineIds.BoundSegment neighbor = Vert(15, x: 0, y0: 0, y1: 8);

        IReadOnlyList<long> ids = DimensionLineIds.CollectRoom(
            Line(),
            [own],
            [neighbor],
            Pad,
            (span, p) => DimensionIdSearchHost.CollectOutlineIds(
                span, [VerticalWall(15, x: -2, yMin: -20, yMax: 20)], p));

        Assert.Equal([1L, 15L], ids);
    }

    [Fact]
    public void ParallelFinishNeighborAtEndIsNotAdded()
    {
        DimensionLineIds.BoundSegment own = Horz(1);
        DimensionLineIds.BoundSegment neighbor = Horz(4, x0: 10, x1: 16);

        IReadOnlyList<long> ids = DimensionLineIds.CollectRoom(Line(), [own], [neighbor], Pad);

        Assert.Equal([1L], ids);
    }

    [Fact]
    public void PerpendicularFinishAwayFromEndsIsNotAdded()
    {
        DimensionLineIds.BoundSegment own = Horz(1);
        DimensionLineIds.BoundSegment neighbor = Vert(6, x: 5, y0: 1, y1: 6);

        IReadOnlyList<long> ids = DimensionLineIds.CollectRoom(Line(), [own], [neighbor], Pad);

        Assert.Equal([1L], ids);
    }

    [Fact]
    public void PerpendicularNeighborAtInternalSegmentJointIsAdded()
    {
        DimensionLineIds.BoundSegment left = Horz(1, x0: 0, x1: 5);
        DimensionLineIds.BoundSegment right = Horz(8, x0: 5, x1: 10);
        DimensionLineIds.BoundSegment tee = Vert(9, x: 5, y0: 0, y1: 4);

        IReadOnlyList<long> ids = DimensionLineIds.CollectRoom(Line(), [left, right], [tee], Pad);

        Assert.Equal([1L, 8L, 9L], ids);
    }

    [Fact]
    public void PerpendicularThroughWallAtSegmentEndIsAdded()
    {
        DimensionLineIds.BoundSegment left = Horz(1, x0: 0, x1: 5);
        DimensionLineIds.BoundSegment right = Horz(8, x0: 5, x1: 10);
        DimensionLineIds.BoundSegment through = Vert(9, x: 5, y0: -2, y1: 4);

        IReadOnlyList<long> ids = DimensionLineIds.CollectRoom(Line(), [left, right], [through], Pad);

        Assert.Equal([1L, 8L, 9L], ids);
    }

    [Fact]
    public void ZeroLengthNeighborIsSkipped()
    {
        DimensionLineIds.BoundSegment own = Horz(1);
        var neighbor = new DimensionLineIds.BoundSegment(new TopologyPoint(0, 0), new TopologyPoint(0, 0), 11);

        IReadOnlyList<long> ids = DimensionLineIds.CollectRoom(Line(), [own], [neighbor], Pad);

        Assert.Equal([1L], ids);
    }

    [Fact]
    public void PerpendicularNeighborThroughEndIsAdded()
    {
        DimensionLineIds.BoundSegment own = Horz(1);
        DimensionLineIds.BoundSegment neighbor = Vert(18, x: 0, y0: -5, y1: 5);

        IReadOnlyList<long> ids = DimensionLineIds.CollectRoom(Line(), [own], [neighbor], Pad);

        Assert.Equal([1L, 18L], ids);
    }

    [Fact]
    public void PerpendicularNeighborWithinConnectedGapIsAdded()
    {
        DimensionLineIds.BoundSegment own = Horz(1);
        DimensionLineIds.BoundSegment neighbor = Vert(16, x: 0, y0: 0.4 / 304.8, y1: 5);

        IReadOnlyList<long> ids = DimensionLineIds.CollectRoom(Line(), [own], [neighbor], Pad);

        Assert.Equal([1L, 16L], ids);
    }

    [Fact]
    public void PerpendicularNeighborBeyondConnectedGapIsNotAdded()
    {
        DimensionLineIds.BoundSegment own = Horz(1);
        DimensionLineIds.BoundSegment neighbor = Vert(17, x: 0, y0: 1.0 / 304.8, y1: 5);

        IReadOnlyList<long> ids = DimensionLineIds.CollectRoom(Line(), [own], [neighbor], Pad);

        Assert.Equal([1L], ids);
    }
}
