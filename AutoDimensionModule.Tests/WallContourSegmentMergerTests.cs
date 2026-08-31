using GeometryUtils;
using Xunit;
using Autodesk.Revit.DB;

namespace AutoDimensionModule.Tests;

public class WallContourSegmentMergerTests
{
    [Fact]
    public void MergedLayerTakesSourceIdFromThickestWall()
    {
        var cladding = new WallContourSourceSegment(
            1,
            new XYZ(0, 0, 0),
            new XYZ(10, 0, 0),
            new XYZ(1, 0, 0),
            0.05);
        var core = new WallContourSourceSegment(
            2,
            new XYZ(1, 0.1, 0),
            new XYZ(4, 0.1, 0),
            new XYZ(1, 0, 0),
            0.4);

        IReadOnlyList<WallContourSourceSegment> merged = WallContourSegmentMerger.MergeCollinearOverlapping(
            [cladding, core],
            maxPerpendicularGap: 0.5,
            maxAxialGap: 1,
            tolerance: 1e-9,
            minGuideWidth: 0.3);

        WallContourSourceSegment layer = Assert.Single(merged);
        Assert.Equal(2, layer.SourceId);
        Assert.True(SegmentMergePredicate.AreParallel(layer.WallDirection, new XYZ(1, 0, 0)));
        Assert.Equal(0.4, layer.Width);
    }
}
