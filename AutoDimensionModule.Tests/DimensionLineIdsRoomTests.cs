using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

// Угол между finish-хордами. Id угла — пробник в RoomLineDimensionIdCollector, здесь не линкуется.
// Своя хорда — вдоль X, [0, 10], y = 0.
public class DimensionLineIdsRoomTests
{
    private static DimensionLineIds.BoundSegment Horz(double x0 = 0, double x1 = 10, double y = 0) =>
        new(new XYZ(x0, y, 0), new XYZ(x1, y, 0));

    private static DimensionLineIds.BoundSegment Vert(double x, double y0, double y1) =>
        new(new XYZ(x, y0, 0), new XYZ(x, y1, 0));

    [Fact]
    public void CornerAtStartIsRecognized()
    {
        DimensionLineIds.BoundSegment own = Horz();
        DimensionLineIds.BoundSegment neighbor = Vert(x: 0, y0: 0, y1: 5);

        Assert.True(DimensionLineIds.IsCornerAt(own, neighbor, own.Start));
    }

    [Fact]
    public void CornerAtFarEndIsRecognized()
    {
        DimensionLineIds.BoundSegment own = Horz();
        DimensionLineIds.BoundSegment neighbor = Vert(x: 10, y0: 5, y1: 0);

        Assert.True(DimensionLineIds.IsCornerAt(own, neighbor, own.End));
        Assert.False(DimensionLineIds.IsCornerAt(own, neighbor, own.Start));
    }

    [Fact]
    public void ParallelNeighborIsNotACorner()
    {
        DimensionLineIds.BoundSegment own = Horz();
        DimensionLineIds.BoundSegment neighbor = Horz(x0: 10, x1: 16);

        Assert.False(DimensionLineIds.IsCornerAt(own, neighbor, own.End));
    }

    [Fact]
    public void PerpendicularAwayFromEndsIsNotACorner()
    {
        DimensionLineIds.BoundSegment own = Horz();
        DimensionLineIds.BoundSegment neighbor = Vert(x: 5, y0: 1, y1: 6);

        Assert.False(DimensionLineIds.IsCornerAt(own, neighbor, own.Start));
        Assert.False(DimensionLineIds.IsCornerAt(own, neighbor, own.End));
    }

    [Fact]
    public void CornerAtInternalSegmentJointIsRecognized()
    {
        DimensionLineIds.BoundSegment left = Horz(x0: 0, x1: 5);
        DimensionLineIds.BoundSegment right = Horz(x0: 5, x1: 10);
        DimensionLineIds.BoundSegment tee = Vert(x: 5, y0: 0, y1: 4);

        Assert.True(DimensionLineIds.IsCornerAt(left, tee, left.End));
        Assert.True(DimensionLineIds.IsCornerAt(right, tee, right.Start));
    }

    [Fact]
    public void ZeroLengthNeighborIsNotACorner()
    {
        DimensionLineIds.BoundSegment own = Horz();
        var neighbor = new DimensionLineIds.BoundSegment(new XYZ(0, 0, 0), new XYZ(0, 0, 0));

        Assert.False(DimensionLineIds.IsCornerAt(own, neighbor, own.Start));
    }

    [Fact]
    public void NeighborThroughEndIsACorner()
    {
        DimensionLineIds.BoundSegment own = Horz();
        DimensionLineIds.BoundSegment neighbor = Vert(x: 0, y0: -5, y1: 5);

        Assert.True(DimensionLineIds.IsCornerAt(own, neighbor, own.Start));
    }

    [Fact]
    public void NeighborWithinConnectedGapIsACorner()
    {
        DimensionLineIds.BoundSegment own = Horz();
        DimensionLineIds.BoundSegment neighbor = Vert(x: 0, y0: UnitManager.MmToFoot(0.9), y1: 5);

        Assert.True(DimensionLineIds.IsCornerAt(own, neighbor, own.Start));
    }

    [Fact]
    public void NeighborBeyondConnectedGapIsNotACorner()
    {
        DimensionLineIds.BoundSegment own = Horz();
        DimensionLineIds.BoundSegment neighbor = Vert(x: 0, y0: UnitManager.MmToFoot(DimensionThresholds.CornerJoinMm + 0.5), y1: 5);

        Assert.False(DimensionLineIds.IsCornerAt(own, neighbor, own.Start));
    }

    [Fact]
    public void IndexedLookupMatchesAllPairsOnScatteredNeighbors()
    {
        var random = new Random(42);
        DimensionLineIds.BoundSegment own = Horz();
        var neighbors = new List<DimensionLineIds.BoundSegment>(203) { own };
        for (int i = 0; i < 200; i++)
        {
            double x = random.Next(-200, 200) + (i % 17 == 0 ? 0 : 20);
            double y0 = random.Next(-200, 200);
            neighbors.Add(Vert(x, y0, y0 + 4));
        }

        neighbors.Add(Vert(x: 0, y0: 0, y1: 6));
        neighbors.Add(Vert(x: 10, y0: -2, y1: 3));

        IReadOnlyList<int> near = CornersNear(own, neighbors);
        Assert.Equal(ScanAllCorners(own, neighbors), near);
        Assert.Contains(neighbors.Count - 2, near);
        Assert.Contains(neighbors.Count - 1, near);
    }

    private static IReadOnlyList<int> CornersNear(
        DimensionLineIds.BoundSegment own,
        IReadOnlyList<DimensionLineIds.BoundSegment> neighbors)
    {
        DimensionLineIds.NeighborEndIndex index = new(neighbors);
        var ids = new SortedSet<int>();
        void Take(XYZ point) => index.CollectNear(point, hit =>
        {
            if (DimensionLineIds.IsCornerAt(own, neighbors[hit], point))
            {
                _ = ids.Add(hit);
            }
        });
        Take(own.Start);
        Take(own.End);
        return [.. ids];
    }

    private static IReadOnlyList<int> ScanAllCorners(
        DimensionLineIds.BoundSegment own,
        IReadOnlyList<DimensionLineIds.BoundSegment> neighbors)
    {
        var ids = new SortedSet<int>();
        for (int index = 0; index < neighbors.Count; index++)
        {
            if (DimensionLineIds.IsCornerAt(own, neighbors[index], own.Start) || DimensionLineIds.IsCornerAt(own, neighbors[index], own.End))
            {
                _ = ids.Add(index);
            }
        }

        return [.. ids];
    }
}
