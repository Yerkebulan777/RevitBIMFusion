using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class WallContourSegmentMergerTests
{
    [Fact]
    public void MergedLayerTakesSourceIdFromThickestWall()
    {
        var cladding = new WallContourSourceSegment(
            1,
            new TopologyPoint(0, 0),
            new TopologyPoint(10, 0),
            new TopologyPoint(1, 0),
            0.05);
        var core = new WallContourSourceSegment(
            2,
            new TopologyPoint(1, 0.1),
            new TopologyPoint(4, 0.1),
            new TopologyPoint(1, 0),
            0.4);

        IReadOnlyList<WallContourSourceSegment> merged = WallContourSegmentMerger.MergeCollinearOverlapping(
            [cladding, core],
            maxPerpendicularGap: 0.5,
            maxAxialGap: 1,
            tolerance: 1e-9,
            minGuideWidth: 0.3);

        WallContourSourceSegment layer = Assert.Single(merged);
        Assert.Equal(2, layer.SourceId);
        Assert.True(SegmentMergePredicate.AreParallel(layer.WallDirection, new TopologyPoint(1, 0)));
        Assert.Equal(0.4, layer.Width);
    }
}
