using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

// уникальные Id линии: только BoundId. Id угла — пробник в RoomLineDimensionIdCollector.
// Outline-полоса — PlanHostSnapshot (нативный Outline), здесь не линкуется.
// Линия — вдоль X, [0, 10], y = 0.
public class DimensionLineIdsRoomTests
{
    private const double Pad = 0.5;

    private static RoomLineCornerJoin.AxisSpan Line(double alongMin = 0, double alongMax = 10, double perpOffset = 0) =>
        new(new XYZ(1, 0, 0), new XYZ(0, 1, 0), alongMin, alongMax, perpOffset);

    private static DimensionLineIds.BoundSegment Horz(long id, double x0 = 0, double x1 = 10, double y = 0) =>
        new(new XYZ(x0, y, 0), new XYZ(x1, y, 0), id);

    private static DimensionLineIds.BoundSegment Vert(long id, double x, double y0, double y1) =>
        new(new XYZ(x, y0, 0), new XYZ(x, y1, 0), id);

    private static IReadOnlyList<long> Collect(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<long> boundIds)
    {
        var own = new DimensionLineIds.BoundSegment[boundIds.Count];
        for (int index = 0; index < boundIds.Count; index++)
        {
            own[index] = Horz(boundIds[index]);
        }

        return DimensionLineIds.CollectRoom(line, own, Pad);
    }

    [Fact]
    public void BoundIdsAreKeptWithoutHosts()
    {
        IReadOnlyList<long> ids = Collect(Line(), [10, 3, 10]);

        Assert.Equal([3L, 10L], ids);
    }

    [Fact]
    public void CornerAtStartDoesNotCopyNeighborId()
    {
        DimensionLineIds.BoundSegment own = Horz(1);
        DimensionLineIds.BoundSegment neighbor = Vert(2, x: 0, y0: 0, y1: 5);

        Assert.True(DimensionLineIds.IsCornerAt(own, neighbor, own.Start));
        Assert.Equal([1L], DimensionLineIds.CollectRoom(Line(), [own], Pad));
    }

    [Fact]
    public void CornerAtFarEndIsRecognized()
    {
        DimensionLineIds.BoundSegment own = Horz(1);
        DimensionLineIds.BoundSegment neighbor = Vert(3, x: 10, y0: 5, y1: 0);

        Assert.True(DimensionLineIds.IsCornerAt(own, neighbor, own.End));
        Assert.False(DimensionLineIds.IsCornerAt(own, neighbor, own.Start));
    }

    [Fact]
    public void ParallelNeighborIsNotACorner()
    {
        DimensionLineIds.BoundSegment own = Horz(1);
        DimensionLineIds.BoundSegment neighbor = Horz(4, x0: 10, x1: 16);

        Assert.False(DimensionLineIds.IsCornerAt(own, neighbor, own.End));
    }

    [Fact]
    public void PerpendicularAwayFromEndsIsNotACorner()
    {
        DimensionLineIds.BoundSegment own = Horz(1);
        DimensionLineIds.BoundSegment neighbor = Vert(6, x: 5, y0: 1, y1: 6);

        Assert.False(DimensionLineIds.IsCornerAt(own, neighbor, own.Start));
        Assert.False(DimensionLineIds.IsCornerAt(own, neighbor, own.End));
    }

    [Fact]
    public void CornerAtInternalSegmentJointIsRecognized()
    {
        DimensionLineIds.BoundSegment left = Horz(1, x0: 0, x1: 5);
        DimensionLineIds.BoundSegment right = Horz(8, x0: 5, x1: 10);
        DimensionLineIds.BoundSegment tee = Vert(9, x: 5, y0: 0, y1: 4);

        Assert.True(DimensionLineIds.IsCornerAt(left, tee, left.End));
        Assert.True(DimensionLineIds.IsCornerAt(right, tee, right.Start));
        Assert.Equal([1L, 8L], DimensionLineIds.CollectRoom(Line(), [left, right], Pad));
    }

    [Fact]
    public void ZeroLengthNeighborIsNotACorner()
    {
        DimensionLineIds.BoundSegment own = Horz(1);
        var neighbor = new DimensionLineIds.BoundSegment(new XYZ(0, 0, 0), new XYZ(0, 0, 0), 11);

        Assert.False(DimensionLineIds.IsCornerAt(own, neighbor, own.Start));
    }

    [Fact]
    public void NeighborThroughEndIsACorner()
    {
        DimensionLineIds.BoundSegment own = Horz(1);
        DimensionLineIds.BoundSegment neighbor = Vert(18, x: 0, y0: -5, y1: 5);

        Assert.True(DimensionLineIds.IsCornerAt(own, neighbor, own.Start));
    }

    [Fact]
    public void NeighborWithinConnectedGapIsACorner()
    {
        DimensionLineIds.BoundSegment own = Horz(1);
        DimensionLineIds.BoundSegment neighbor = Vert(16, x: 0, y0: 0.9 / 304.8, y1: 5);

        Assert.True(DimensionLineIds.IsCornerAt(own, neighbor, own.Start));
    }

    [Fact]
    public void NeighborBeyondConnectedGapIsNotACorner()
    {
        DimensionLineIds.BoundSegment own = Horz(1);
        DimensionLineIds.BoundSegment neighbor = Vert(17, x: 0, y0: 1.5 / 304.8, y1: 5);

        Assert.False(DimensionLineIds.IsCornerAt(own, neighbor, own.Start));
    }

    [Fact]
    public void IndexedLookupMatchesAllPairsOnScatteredNeighbors()
    {
        var random = new Random(42);
        DimensionLineIds.BoundSegment own = Horz(1);
        var neighbors = new List<DimensionLineIds.BoundSegment>(203) { own };
        for (int i = 0; i < 200; i++)
        {
            double x = random.Next(-200, 200) + (i % 17 == 0 ? 0 : 20);
            double y0 = random.Next(-200, 200);
            neighbors.Add(Vert(100 + i, x, y0, y0 + 4));
        }

        neighbors.Add(Vert(9, x: 0, y0: 0, y1: 6));
        neighbors.Add(Vert(11, x: 10, y0: -2, y1: 3));

        IReadOnlyList<long> near = CornersNear(own, neighbors);
        Assert.Equal(ScanAllCorners(own, neighbors), near);
        Assert.Contains(9L, near);
        Assert.Contains(11L, near);
    }

    private static IReadOnlyList<long> CornersNear(
        DimensionLineIds.BoundSegment own,
        IReadOnlyList<DimensionLineIds.BoundSegment> neighbors)
    {
        DimensionLineIds.NeighborEndIndex index = new(neighbors);
        var ids = new SortedSet<long>();
        void Take(XYZ point) => index.CollectNear(point, hit =>
        {
            if (DimensionLineIds.IsCornerAt(own, neighbors[hit], point))
            {
                _ = ids.Add(neighbors[hit].Id);
            }
        });
        Take(own.Start);
        Take(own.End);
        return [.. ids];
    }

    private static IReadOnlyList<long> ScanAllCorners(
        DimensionLineIds.BoundSegment own,
        IReadOnlyList<DimensionLineIds.BoundSegment> neighbors)
    {
        var ids = new SortedSet<long>();
        foreach (DimensionLineIds.BoundSegment neighbor in neighbors)
        {
            if (DimensionLineIds.IsCornerAt(own, neighbor, own.Start) || DimensionLineIds.IsCornerAt(own, neighbor, own.End))
            {
                _ = ids.Add(neighbor.Id);
            }
        }

        return [.. ids];
    }
}
