using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

// уникальные Id на стадии 07: BoundId ∪ перпендикулярные finish-стыки на концах.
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

    private static IReadOnlyList<long> Collect(
        RoomLineCornerJoin.AxisSpan line,
        IReadOnlyList<long> boundIds)
    {
        var own = new DimensionLineIds.BoundSegment[boundIds.Count];
        for (int index = 0; index < boundIds.Count; index++)
        {
            own[index] = Horz(boundIds[index]);
        }

        return DimensionLineIds.CollectRoom(line, own, [], Pad);
    }

    [Fact]
    public void BoundIdsAreKeptWithoutHosts()
    {
        IReadOnlyList<long> ids = Collect(Line(), [10, 3, 10]);

        Assert.Equal([3L, 10L], ids);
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

        IReadOnlyList<long> ids = DimensionLineIds.CollectRoom(Line(), [own], [neighbor], Pad);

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
        var neighbor = new DimensionLineIds.BoundSegment(new XYZ(0, 0, 0), new XYZ(0, 0, 0), 11);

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
