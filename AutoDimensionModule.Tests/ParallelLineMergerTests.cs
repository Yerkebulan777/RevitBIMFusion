using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class ParallelLineMergerTests
{
    [Fact]
    public void Merge_collinear_same_perp_joins()
    {
        var dir = new TopologyPoint(1, 0);
        var perp = new TopologyPoint(0, 1);
        var a = new CanonicalLine<int>(dir, perp, 0, 1, 0, [1]);
        var b = new CanonicalLine<int>(dir, perp, 1.1, 2, 0, [2]); // gap 0.1
        var merged = ParallelLineMerger.Merge([a, b], parallelOffset: 0.5, overlapParallelOffset: 0.5, collinearGap: 0.2);
        Assert.Single(merged);
        Assert.Equal(new[] { 1, 2 }, merged[0].Payloads);
    }

    [Fact]
    public void Merge_collinear_opposite_perp_does_not_join()
    {
        var dir = new TopologyPoint(1, 0);
        var perpA = new TopologyPoint(0, 1);
        var perpB = new TopologyPoint(0, -1);
        var a = new CanonicalLine<int>(dir, perpA, 0, 1, 0, [1]);
        var b = new CanonicalLine<int>(dir, perpB, 1.1, 2, 0, [2]); // gap 0.1
        var merged = ParallelLineMerger.Merge([a, b], parallelOffset: 0.5, overlapParallelOffset: 0.5, collinearGap: 0.2);
        Assert.Equal(2, merged.Count);
    }
}
