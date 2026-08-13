using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class LoopGapCloserTests
{
    private const double GapLimit = 0.5;
    private const double Connected = 1e-6;
    private const double ParallelSin = 0.052336; // sin 3°
    private const double CollinearPerp = 0.05;
    private const double IntersectionEpsilon = 1e-9;

    [Fact]
    public void InsertsEdgeWhenGapExceedsLimit()
    {
        PlanarSegment[] open =
        [
            new(new TopologyPoint(0, 0), new TopologyPoint(10, 0)),
            new(new TopologyPoint(10, 0), new TopologyPoint(10, 10)),
            new(new TopologyPoint(10, 10), new TopologyPoint(0, 10)),
        ];

        LoopGapCloseResult result = Close(open);

        Assert.Equal(1, result.Inserted);
        Assert.Equal(0, result.Corners);
        Assert.Equal(0, result.Collinear);
        Assert.Equal(4, result.Segments.Count);
        Assert.Equal(0, result.Segments[3].Start.X, 6);
        Assert.Equal(10, result.Segments[3].Start.Y, 6);
        Assert.Equal(0, result.Segments[3].End.X, 6);
        Assert.Equal(0, result.Segments[3].End.Y, 6);
    }

    [Fact]
    public void PullsCollinearEndsToMidpointWhenGapBelowLimit()
    {
        PlanarSegment[] split =
        [
            new(new TopologyPoint(0, 0), new TopologyPoint(5, 0)),
            new(new TopologyPoint(5.3, 0), new TopologyPoint(10, 0)),
            new(new TopologyPoint(10, 0), new TopologyPoint(10, 1)),
            new(new TopologyPoint(10, 1), new TopologyPoint(0, 1)),
            new(new TopologyPoint(0, 1), new TopologyPoint(0, 0)),
        ];

        LoopGapCloseResult result = Close(split);

        Assert.Equal(0, result.Inserted);
        Assert.Equal(1, result.Collinear);
        Assert.Equal(5.15, result.Segments[0].End.X, 6);
        Assert.Equal(5.15, result.Segments[1].Start.X, 6);
    }

    [Fact]
    public void ExtendsCornerToIntersectionWhenGapBelowLimit()
    {
        PlanarSegment[] gappedL =
        [
            new(new TopologyPoint(0, 0), new TopologyPoint(5, 0)),
            new(new TopologyPoint(5.2, 0.2), new TopologyPoint(5.2, 10)),
            new(new TopologyPoint(5.2, 10), new TopologyPoint(0, 10)),
            new(new TopologyPoint(0, 10), new TopologyPoint(0, 0)),
        ];

        LoopGapCloseResult result = Close(gappedL);

        Assert.Equal(0, result.Inserted);
        Assert.Equal(1, result.Corners);
        Assert.Equal(5.2, result.Segments[0].End.X, 6);
        Assert.Equal(0, result.Segments[0].End.Y, 6);
        Assert.Equal(5.2, result.Segments[1].Start.X, 6);
        Assert.Equal(0, result.Segments[1].Start.Y, 6);
    }

    [Fact]
    public void ExtendsCornerEvenWhenGapExceedsLimit()
    {
        PlanarSegment[] wideL =
        [
            new(new TopologyPoint(0, 0), new TopologyPoint(10, 0)),
            new(new TopologyPoint(12, 2), new TopologyPoint(12, 10)),
            new(new TopologyPoint(12, 10), new TopologyPoint(0, 10)),
            new(new TopologyPoint(0, 10), new TopologyPoint(0, 0)),
        ];

        LoopGapCloseResult result = Close(wideL);

        Assert.Equal(0, result.Inserted);
        Assert.Equal(1, result.Corners);
        Assert.Equal(12, result.Segments[0].End.X, 6);
        Assert.Equal(0, result.Segments[0].End.Y, 6);
        Assert.Equal(12, result.Segments[1].Start.X, 6);
        Assert.Equal(0, result.Segments[1].Start.Y, 6);
    }

    [Fact]
    public void LeavesClosedLoopUnchanged()
    {
        PlanarSegment[] square =
        [
            new(new TopologyPoint(0, 0), new TopologyPoint(1, 0)),
            new(new TopologyPoint(1, 0), new TopologyPoint(1, 1)),
            new(new TopologyPoint(1, 1), new TopologyPoint(0, 1)),
            new(new TopologyPoint(0, 1), new TopologyPoint(0, 0)),
        ];

        LoopGapCloseResult result = Close(square);

        Assert.Equal(0, result.Inserted);
        Assert.Equal(0, result.Corners);
        Assert.Equal(0, result.Collinear);
        Assert.Equal(4, result.Segments.Count);
    }

    private static LoopGapCloseResult Close(IReadOnlyList<PlanarSegment> segments) =>
        LoopGapCloser.Close(segments, GapLimit, Connected, ParallelSin, CollinearPerp, IntersectionEpsilon);
}
