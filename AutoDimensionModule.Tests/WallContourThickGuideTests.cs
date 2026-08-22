using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

// Направление контура периметра — по стене ≥ minGuideWidth; обшивка только подтягивается.
public class WallContourThickGuideTests
{
    private const double MinWidth = 0.3;
    private const double MaxPerp = 1.0;
    private const double MaxSin = 0.05; // ≈ 2.9°
    private const double MaxGap = 1.0;

    private static WallContourSourceSegment Horizontal(
        long id,
        double x0,
        double x1,
        double y,
        double width,
        TopologyPoint? direction = null) =>
        new(id, new TopologyPoint(x0, y), new TopologyPoint(x1, y), direction ?? new TopologyPoint(1, 0), width);

    [Fact]
    public void ThinCladdingDirectionSnapsToThickWall()
    {
        WallContourSourceSegment thick = Horizontal(1, 0, 10, 0, width: 0.4);
        var thinDir = new TopologyPoint(1, 0.04).Normalize();
        var thin = new WallContourSourceSegment(
            2,
            new TopologyPoint(0, 0.2),
            new TopologyPoint(0, 0.2) + (thinDir * 10),
            thinDir,
            0.05);

        IReadOnlyList<WallContourSourceSegment> aligned = WallContourThickGuide.AlignThinToThick(
            [thick, thin],
            MinWidth,
            MaxPerp,
            MaxSin,
            MaxGap);

        WallContourSourceSegment snapped = Assert.Single(aligned, s => s.SourceId == 2);
        Assert.True(SegmentMergePredicate.AreParallel(snapped.WallDirection, thick.WallDirection));
        Assert.True(snapped.WallDirection.Dot(thinDir) > 0);
    }

    [Fact]
    public void ThinWithoutThickNeighborKeepsDirection()
    {
        var thinDir = new TopologyPoint(1, 0.04).Normalize();
        var thin = new WallContourSourceSegment(
            2,
            new TopologyPoint(0, 0),
            new TopologyPoint(0, 0) + (thinDir * 10),
            thinDir,
            0.05);

        IReadOnlyList<WallContourSourceSegment> aligned = WallContourThickGuide.AlignThinToThick(
            [thin],
            MinWidth,
            MaxPerp,
            MaxSin,
            MaxGap);

        Assert.Equal(thinDir, Assert.Single(aligned).WallDirection);
    }

    [Fact]
    public void ColumnWidthZeroIsNotSnapped()
    {
        WallContourSourceSegment thick = Horizontal(1, 0, 10, 0, width: 0.4);
        var columnDir = new TopologyPoint(1, 0.04).Normalize();
        var column = new WallContourSourceSegment(
            8,
            new TopologyPoint(4, 0.2),
            new TopologyPoint(4, 0.2) + (columnDir * 1),
            columnDir,
            0);

        IReadOnlyList<WallContourSourceSegment> aligned = WallContourThickGuide.AlignThinToThick(
            [thick, column],
            MinWidth,
            MaxPerp,
            MaxSin,
            MaxGap);

        Assert.Equal(columnDir, Assert.Single(aligned, s => s.SourceId == 8).WallDirection);
    }
}
