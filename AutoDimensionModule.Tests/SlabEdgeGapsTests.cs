using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class SlabEdgeGapsTests
{
    private const double Mm = 1 / 304.8;
    private const double ParallelSin = 0.02;

    private static WallContourSourceSegment Wall(long id, double x0, double y0, double x1, double y1)
    {
        var start = new XYZ(x0 * Mm, y0 * Mm, 0);
        var end = new XYZ(x1 * Mm, y1 * Mm, 0);
        return new WallContourSourceSegment(id, start, end, (end - start).Normalize(), 200 * Mm);
    }

    private static (XYZ Start, XYZ End) Edge(double x0, double y0, double x1, double y1)
        => (new XYZ(x0 * Mm, y0 * Mm, 0), new XYZ(x1 * Mm, y1 * Mm, 0));

    [Fact]
    public void InteriorGapBetweenCollinearWallsIsUncovered()
    {
        List<WallContourSourceSegment> gaps = SlabEdgeGaps.Uncovered(
            [Edge(-625, 14375, 29675, 14375)],
            slabId: 99,
            [
                Wall(1, 125, 14273, 12425, 14273),
                Wall(2, 14625, 14273, 29425, 14273),
                Wall(3, 29560, -125, 29560, 14375),
            ],
            coverDistance: 1000 * Mm,
            minLength: 300 * Mm,
            ParallelSin);

        WallContourSourceSegment gap = Assert.Single(gaps);
        Assert.Equal(99, gap.SourceId);
        Assert.Equal(12425 * Mm, gap.Start.X, 6);
        Assert.Equal(14625 * Mm, gap.End.X, 6);
        Assert.Equal(14375 * Mm, gap.Start.Y, 6);
    }

    [Fact]
    public void WallFartherThanCoverLeavesEdgeOpen()
    {
        List<WallContourSourceSegment> gaps = SlabEdgeGaps.Uncovered(
            [Edge(0, 0, 10000, 0)],
            slabId: 7,
            [Wall(1, 0, 3000, 10000, 3000)],
            coverDistance: 1000 * Mm,
            minLength: 300 * Mm,
            ParallelSin);

        WallContourSourceSegment gap = Assert.Single(gaps);
        Assert.Equal(10000 * Mm, gap.Start.DistanceTo(gap.End), 6);
    }

    [Fact]
    public void CollinearSketchPiecesAreJudgedAsOneEdge()
    {
        List<WallContourSourceSegment> gaps = SlabEdgeGaps.Uncovered(
            [Edge(0, 0, 600, 0), Edge(600, 0, 1200, 0), Edge(1200, 0, 1200, 5000)],
            slabId: 7,
            [Wall(1, 1300, 0, 1300, 5000)],
            coverDistance: 1000 * Mm,
            minLength: 300 * Mm,
            ParallelSin);

        WallContourSourceSegment gap = Assert.Single(gaps);
        Assert.Equal(1200 * Mm, gap.Start.DistanceTo(gap.End), 6);
    }

    [Fact]
    public void SkewedWallCoversOnlyItsNearPart()
    {
        List<WallContourSourceSegment> gaps = SlabEdgeGaps.Uncovered(
            [Edge(0, 0, 10000, 0)],
            slabId: 7,
            [Wall(1, 0, 900, 10000, 1100)],
            coverDistance: 1000 * Mm,
            minLength: 300 * Mm,
            ParallelSin);

        WallContourSourceSegment gap = Assert.Single(gaps);
        Assert.Equal(5000 * Mm, gap.Start.X, 6);
        Assert.Equal(10000 * Mm, gap.End.X, 6);
    }

    [Fact]
    public void LargestLoopIsTheOuterOneEvenAroundALongShaft()
    {
        List<(XYZ Start, XYZ End)> outer = [Edge(0, 0, 10000, 0), Edge(10000, 0, 10000, 10000), Edge(10000, 10000, 0, 10000), Edge(0, 10000, 0, 0)];
        List<(XYZ Start, XYZ End)> shaft = [];
        for (int i = 0; i < 20; i++)
        {
            shaft.Add(Edge(1000 + (i * 400), 1000, 1200 + (i * 400), 9000));
            shaft.Add(Edge(1200 + (i * 400), 9000, 1400 + (i * 400), 1000));
        }

        shaft.Add(Edge(9000, 1000, 1000, 1000));

        Assert.Same(outer, SlabEdgeGaps.LargestLoop([shaft, outer]));
    }
}
