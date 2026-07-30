using AutoDimensionTopology;
using Xunit;

namespace AutoDimensionTopology.Tests;

public sealed class TopologyBuilderTests
{
    [Fact]
    public void BuildsRectangleCycle()
    {
        TopologyBuildResult result = TopologyBuilder.Build(Rectangle(), Options(), OutsideRectangle);

        Assert.True(result.ExteriorCycle is not null, $"faces={result.Stats.Faces}, rejected={result.Stats.OutsideRejected}, walks={result.Stats.WalkFailed}, pruned={result.Stats.PrunedEdges}");
        Assert.Equal(4, result.ExteriorCycle!.Edges.Count);
        Assert.NotEqual(0, result.ExteriorCycle.Area);
    }

    [Fact]
    public void BridgesCollinearGapWhenOneSideIsOutside()
    {
        var segments = new List<TopologySegment>
        {
            Segment(0, 0, 0, 4000, 0),
            Segment(1, 5200, 0, 9000, 0),
            Segment(2, 9000, 0, 9000, 4000),
            Segment(3, 9000, 4000, 0, 4000),
            Segment(4, 0, 4000, 0, 0),
        };

        TopologyBuildResult result = TopologyBuilder.Build(segments, Options(), OutsideRectangleWithGap);

        Assert.Equal(1, result.Stats.BridgedGaps);
        Assert.True(result.ExteriorCycle is not null, $"faces={result.Stats.Faces}, rejected={result.Stats.OutsideRejected}, walks={result.Stats.WalkFailed}, pruned={result.Stats.PrunedEdges}");
    }

    [Fact]
    public void RejectsBridgeWhenBothSidesAreOutside()
    {
        var segments = new List<TopologySegment>
        {
            Segment(0, 0, 0, 4000, 0),
            Segment(1, 5200, 0, 9000, 0),
            Segment(2, 9000, 0, 9000, 4000),
            Segment(3, 9000, 4000, 0, 4000),
            Segment(4, 0, 4000, 0, 0),
        };

        TopologyBuildResult result = TopologyBuilder.Build(segments, Options(), static (_, _, _) => true);

        Assert.Equal(0, result.Stats.BridgedGaps);
        Assert.Null(result.ExteriorCycle);
    }

    [Fact]
    public void KeepsReachableCycleWhenGraphContainsDeadEnd()
    {
        var segments = new List<TopologySegment>
        {
            Segment(0, 0, 0, 0, 4000),
            Segment(1, 0, 4000, 4000, 4000),
            Segment(2, 4000, 4000, 4000, 0),
            Segment(3, 4000, 0, 0, 0),
            Segment(4, 7000, 0, 7000, 1000),
        };

        TopologyBuildResult result = TopologyBuilder.Build(segments, Options(), OutsideRectangle);

        Assert.NotNull(result.ExteriorCycle);
        Assert.True(result.Stats.PrunedEdges > 0);
    }

    private static TopologyBuildOptions Options() => new(300, 1500, 300);

    private static TopologySegment Segment(long id, double startX, double startY, double endX, double endY)
    {
        TopologyPoint direction = new(endX - startX, endY - startY);
        TopologyPoint perpendicular = new(-direction.Y, direction.X);
        return new TopologySegment(id, new TopologyPoint(startX, startY), new TopologyPoint(endX, endY), perpendicular, 100);
    }

    private static List<TopologySegment> Rectangle() => new()
    {
        Segment(0, 0, 0, 4000, 0),
        Segment(1, 4000, 0, 4000, 3000),
        Segment(2, 4000, 3000, 0, 3000),
        Segment(3, 0, 3000, 0, 0),
    };

    private static bool OutsideRectangle(TopologyPoint point, TopologyPoint normal, double halfWidth)
    {
        TopologyPoint probe = point + (normal * (halfWidth + 300));
        return probe.X < 0 || probe.Y < 0 || probe.X > 4000 || probe.Y > 3000;
    }

    private static bool OutsideRectangleWithGap(TopologyPoint point, TopologyPoint normal, double halfWidth)
    {
        if (point.X > 4000 && point.X < 5200)
        {
            return normal.Y < 0;
        }

        return OutsideRectangle(point, normal, halfWidth);
    }
}
