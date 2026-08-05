using GeometryUtils;
using Xunit;

namespace GeometryUtils.Tests;

public sealed class WallContourTipStitcherTests
{
    private const double MaxExtension = 1500.0;
    private static readonly double MaxWallAngleSin = Math.Sin(3 * Math.PI / 180);
    private const double Tolerance = 1e-9;

    [Fact]
    public void TryStitch_FourAxisRectangle_ReturnsClosedRing()
    {
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 4000, 0, 1, 0),
            Seg(2, 4000, 3000, 4000, 0, 0, -1),
            Seg(3, 4000, 3000, 0, 3000, -1, 0),
            Seg(4, 0, 3000, 0, 0, 0, -1)
        ];

        WallContourBuildResult? result =
            WallContourTipStitcher.TryStitch(segments, MaxExtension, Tolerance);

        Assert.NotNull(result);
        Assert.Null(result!.FailureReason);
        Assert.Empty(result.Hangs);
        Assert.Equal(4, result.Edges.Count);
        AssertClosed(result.Edges);
    }

    [Fact]
    public void TryStitch_TipGapWithinMaximum_ClosesAtMidpoint()
    {
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 1200, 0, 4000, 0, 1, 0),
            Seg(2, 4000, 0, 4000, 3000, 0, 1),
            Seg(3, 4000, 3000, 0, 3000, -1, 0),
            Seg(4, 0, 3000, 0, 0, 0, -1)
        ];

        WallContourBuildResult? result =
            WallContourTipStitcher.TryStitch(segments, MaxExtension, Tolerance);

        Assert.NotNull(result);
        AssertClosed(result!.Edges);
        AssertWallEdgesParallel(result.Edges);
        Assert.Equal(5, result.Edges.Count);
        Assert.Equal(new TopologyPoint(600, 0), result.Edges[0].Start);
        Assert.Equal(WallContourEdgeKind.GapConnector, result.Edges[^1].Kind);
        Assert.Equal(new TopologyPoint(0, 0), result.Edges[^1].Start);
        Assert.Equal(new TopologyPoint(600, 0), result.Edges[^1].End);
    }

    [Fact]
    public void TryStitch_TipGapBeyondMaximum_ReturnsNull()
    {
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 2000, 0, 4000, 0, 1, 0),
            Seg(2, 4000, 0, 4000, 3000, 0, 1),
            Seg(3, 4000, 3000, 0, 3000, -1, 0),
            Seg(4, 0, 3000, 0, 0, 0, -1)
        ];

        WallContourBuildResult? result =
            WallContourTipStitcher.TryStitch(segments, MaxExtension, Tolerance);

        Assert.Null(result);
    }

    /// <summary>
    /// 5231296-like: tip↔tip ≈1697 > ray, пересечение осей (1200,0) в ±ray от обоих торцов.
    /// </summary>
    [Fact]
    public void TryStitch_TipGapBeyondRay_IntersectionWithinRay_Closes()
    {
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 4000, 0, 1, 0),
            Seg(2, 4000, 0, 4000, 3000, 0, 1),
            Seg(3, 4000, 3000, 1200, 3000, -1, 0),
            Seg(4, 1200, 3000, 1200, 1200, 0, -1)
        ];

        double tipGap = new TopologyPoint(1200, 1200).DistanceTo(new TopologyPoint(0, 0));
        Assert.True(tipGap > MaxExtension);

        WallContourBuildResult? result =
            WallContourTipStitcher.TryStitch(segments, MaxExtension, Tolerance);

        Assert.NotNull(result);
        AssertClosed(result!.Edges);
        AssertWallEdgesParallel(result.Edges);
        Assert.Equal(new TopologyPoint(1200, 0), result.Edges[0].Start);
        Assert.Equal(new TopologyPoint(1200, 0), result.Edges[^1].End);
    }

    /// <summary>Разрыв у дуги ~4000 мм: facade-extend порог 5000 замыкает прямые фасады.</summary>
    [Fact]
    public void TryStitch_FacadeGapAbout4000_ClosesWithFacadeExtendMax()
    {
        const double facadeExtendMax = 5000.0;
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 4000, 0, 1, 0),
            Seg(2, 4000, 0, 4000, 3000, 0, 1),
            Seg(3, 4000, 3000, 0, 3000, -1, 0),
            Seg(4, 0, 4000, 0, 3000, 0, -1)
        ];

        Assert.Null(WallContourTipStitcher.TryStitch(segments, MaxExtension, Tolerance));

        WallContourBuildResult? result =
            WallContourTipStitcher.TryStitch(segments, facadeExtendMax, Tolerance);

        Assert.NotNull(result);
        AssertClosed(result!.Edges);
    }

    /// <summary>
    /// «Красный» остров первым в списке; старт только по чёрным id периметра — кольцо без острова.
    /// </summary>
    [Fact]
    public void TryStitch_PreferredBlackStart_IgnoresLeadingOrphan()
    {
        List<WallContourSourceSegment> segments =
        [
            Seg(99, 20000, 20000, 21000, 20000, 1, 0), // красный остров вне здания
            Seg(1, 0, 0, 4000, 0, 1, 0),
            Seg(2, 4000, 0, 4000, 3000, 0, 1),
            Seg(3, 4000, 3000, 0, 3000, -1, 0),
            Seg(4, 0, 3000, 0, 0, 0, -1)
        ];

        WallContourBuildResult? withoutSeed =
            WallContourTipStitcher.TryStitch(segments, MaxExtension, Tolerance);
        Assert.Null(withoutSeed); // старт с 99 → не замкнёт периметр

        WallContourBuildResult? withBlackSeed =
            WallContourTipStitcher.TryStitch(segments, MaxExtension, Tolerance, [1, 2, 3, 4]);

        Assert.NotNull(withBlackSeed);
        AssertClosed(withBlackSeed!.Edges);
        Assert.DoesNotContain(withBlackSeed.Edges, edge => edge.SourceId == 99);
    }

    [Fact]
    public void TryStitch_PreferredIdsMissing_ReturnsNull()
    {
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 4000, 0, 1, 0),
            Seg(2, 4000, 0, 4000, 3000, 0, 1),
            Seg(3, 4000, 3000, 0, 3000, -1, 0),
            Seg(4, 0, 3000, 0, 0, 0, -1)
        ];

        Assert.Null(WallContourTipStitcher.TryStitch(segments, MaxExtension, Tolerance, [42]));
    }

    private static void AssertClosed(IReadOnlyList<WallContourEdge> edges)
    {
        Assert.True(edges.Count >= 3);
        for (int i = 0; i < edges.Count; i++)
        {
            WallContourEdge next = edges[(i + 1) % edges.Count];
            Assert.True(edges[i].End.DistanceTo(next.Start) <= Tolerance);
        }
    }

    private static void AssertWallEdgesParallel(IReadOnlyList<WallContourEdge> edges)
    {
        foreach (WallContourEdge edge in edges.Where(edge => edge.Kind == WallContourEdgeKind.Wall))
        {
            TopologyPoint delta = edge.End - edge.Start;
            double cross = Math.Abs(edge.WallDirection.Normalize().Cross(delta));
            Assert.True(cross <= MaxWallAngleSin * delta.Length);
        }
    }

    private static WallContourSourceSegment Seg(long id, double x1, double y1, double x2, double y2, double dx, double dy) =>
        new(id, new TopologyPoint(x1, y1), new TopologyPoint(x2, y2), new TopologyPoint(dx, dy));
}
