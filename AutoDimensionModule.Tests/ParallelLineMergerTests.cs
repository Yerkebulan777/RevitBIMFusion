using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class ParallelLineMergerTests
{
    private sealed record TestLine(
        TopologyPoint Direction,
        TopologyPoint Perpendicular,
        double AlongMin,
        double AlongMax,
        double PerpOffset,
        IReadOnlyList<int> Payloads) : IParallelLineSegment<int>
    {
        public static TestLine Create(
            TopologyPoint direction,
            TopologyPoint perpendicular,
            double alongMin,
            double alongMax,
            double perpOffset,
            IReadOnlyList<int> payloads) =>
            new(direction, perpendicular, alongMin, alongMax, perpOffset, payloads);
    }

    [Fact]
    public void Merge_collinear_same_perp_joins()
    {
        var dir = new TopologyPoint(1, 0);
        var perp = new TopologyPoint(0, 1);
        var a = new TestLine(dir, perp, 0, 1, 0, [1]);
        var b = new TestLine(dir, perp, 1.1, 2, 0, [2]); // gap 0.1
        var merged = ParallelLineMerger.Merge<TestLine, int>([a, b], parallelOffset: 0.5, overlapParallelOffset: 0.5, collinearGap: 0.2, TestLine.Create);
        Assert.Single(merged);
        Assert.Equal(new[] { 1, 2 }, merged[0].Payloads);
    }

    [Fact]
    public void Merge_collinear_opposite_perp_does_not_join()
    {
        var dir = new TopologyPoint(1, 0);
        var perpA = new TopologyPoint(0, 1);
        var perpB = new TopologyPoint(0, -1);
        var a = new TestLine(dir, perpA, 0, 1, 0, [1]);
        var b = new TestLine(dir, perpB, 1.1, 2, 0, [2]); // gap 0.1
        var merged = ParallelLineMerger.Merge<TestLine, int>([a, b], parallelOffset: 0.5, overlapParallelOffset: 0.5, collinearGap: 0.2, TestLine.Create);
        Assert.Equal(2, merged.Count);
    }
}
