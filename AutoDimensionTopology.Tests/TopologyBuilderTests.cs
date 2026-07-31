using AutoDimensionTopology;
using Xunit;

namespace AutoDimensionTopology.Tests;

public sealed class TopologyBuilderTests
{
    [Fact]
    public void BuildsRectangleCycle()
    {
        TopologyBuildResult result = TopologyBuilder.Build(InputRectangle(), Options(), OutsideRectangle);

        Assert.True(result.ExteriorCycle is not null, $"faces={result.Stats.Faces}, components={result.Stats.CyclicComponents}, pruned={result.Stats.PrunedEdges}");
        Assert.Equal(4, result.ExteriorCycle!.Edges.Count);
        Assert.NotEqual(0, result.ExteriorCycle.Area);
    }

    [Fact]
    public void BridgesCollinearGapWhenOneSideIsOutside()
    {
        var segments = new List<TopologyInputSegment>
        {
            Input(0, 0, 0, 4000, 0),
            Input(1, 5200, 0, 9000, 0),
            Input(2, 9000, 0, 9000, 4000),
            Input(3, 9000, 4000, 0, 4000),
            Input(4, 0, 4000, 0, 0),
        };

        TopologyBuildResult result = TopologyBuilder.Build(segments, Options(), OutsideRectangleWithGap);

        Assert.Equal(1, result.Stats.BridgedGaps);
        Assert.True(result.ExteriorCycle is not null, $"faces={result.Stats.Faces}, components={result.Stats.CyclicComponents}, pruned={result.Stats.PrunedEdges}");
    }

    [Fact]
    public void RejectsBridgeWhenBothSidesAreOutside()
    {
        var segments = new List<TopologyInputSegment>
        {
            Input(0, 0, 0, 4000, 0),
            Input(1, 5200, 0, 9000, 0),
            Input(2, 9000, 0, 9000, 4000),
            Input(3, 9000, 4000, 0, 4000),
            Input(4, 0, 4000, 0, 0),
        };

        TopologyBuildResult result = TopologyBuilder.Build(segments, Options(), static (_, _, _) => true);

        Assert.Equal(0, result.Stats.BridgedGaps);
        Assert.Null(result.ExteriorCycle);
    }

    [Fact]
    public void KeepsReachableCycleWhenGraphContainsDeadEnd()
    {
        var segments = new List<TopologyInputSegment>
        {
            Input(0, 0, 0, 0, 4000),
            Input(1, 0, 4000, 4000, 4000),
            Input(2, 4000, 4000, 4000, 0),
            Input(3, 4000, 0, 0, 0),
            Input(4, 7000, 0, 7000, 1000, false),
        };

        TopologyBuildResult result = TopologyBuilder.Build(segments, Options(), OutsideRectangle);

        Assert.NotNull(result.ExteriorCycle);
        Assert.True(result.Stats.PrunedEdges > 0);
    }

    [Fact]
    public void BuildsCycleAcrossSmallLContactGap()
    {
        IReadOnlyList<TopologyInputSegment> segments =
        [
            Input(0, 0, 0, 3975, 0),
            Input(1, 4000, 25, 4000, 3000),
            Input(2, 4000, 3000, 0, 3000),
            Input(3, 0, 3000, 0, 0),
        ];

        TopologyBuildResult result = TopologyBuilder.Build(segments, Options(), OutsideRectangle);

        Assert.NotNull(result.ExteriorCycle);
        Assert.Equal(4, result.ExteriorCycle!.Edges.Count);
    }

    [Fact]
    public void DoesNotJoinCloseParallelWalls()
    {
        IReadOnlyList<TopologyInputSegment> segments =
        [
            .. InputRectangle(),
            Input(10, 200, 100, 3800, 100, false),
        ];

        TopologyBuildResult result = TopologyBuilder.Build(segments, Options(), OutsideRectangle);

        Assert.NotNull(result.ExteriorCycle);
        Assert.DoesNotContain(result.ExteriorCycle!.Edges, edge => edge.Segment.SourceId == 10);
    }

    [Fact]
    public void KeepsConcaveUShape()
    {
        TopologyBuildResult result = TopologyBuilder.Build(ConcaveUShape(), Options(), static (_, _, _) => true);

        Assert.NotNull(result.ExteriorCycle);
        Assert.Equal(8, result.ExteriorCycle!.Edges.Count);
    }

    [Fact]
    public void RemovesMultipleInteriorBranches()
    {
        IReadOnlyList<TopologyInputSegment> segments =
        [
            .. InputRectangle(),
            Input(10, 1000, 0, 1000, 2000, false),
            Input(11, 2500, 3000, 2500, 1000, false),
            Input(12, 4000, 1200, 2500, 1200, false),
        ];

        TopologyBuildResult result = TopologyBuilder.Build(segments, Options(), OutsideRectangle);

        Assert.NotNull(result.ExteriorCycle);
        Assert.All(result.ExteriorCycle!.Edges, edge => Assert.True(edge.Segment.SourceId < 10));
    }

    [Fact]
    public void RemovesBridgeToInnerClosedCycle()
    {
        IReadOnlyList<TopologyInputSegment> segments =
        [
            .. InputRectangle(),
            Input(10, 4000, 1500, 3200, 1500, false),
            Input(11, 3200, 1000, 2400, 1000, false),
            Input(12, 2400, 1000, 2400, 2000, false),
            Input(13, 2400, 2000, 3200, 2000, false),
            Input(14, 3200, 2000, 3200, 1000, false),
        ];

        TopologyBuildResult result = TopologyBuilder.Build(segments, Options(), OutsideRectangle);

        Assert.NotNull(result.ExteriorCycle);
        Assert.DoesNotContain(result.ExteriorCycle!.Edges, edge => edge.Segment.SourceId >= 10);
        Assert.True(result.Stats.RemovedGraphBridges > 0);
    }

    [Fact]
    public void SelectsLargerAreaBeforeCandidatePerimeterLength()
    {
        IReadOnlyList<TopologyInputSegment> segments =
        [
            Input(0, 0, 0, 10000, 0, false),
            Input(1, 10000, 0, 10000, 8000, false),
            Input(2, 10000, 8000, 0, 8000, false),
            Input(3, 0, 8000, 0, 0, false),
            .. InputStar(100, 5000, 4000, 3000, 800, 20),
        ];

        TopologyBuildResult result = TopologyBuilder.Build(segments, Options(), static (_, _, _) => true);

        Assert.NotNull(result.ExteriorCycle);
        Assert.All(result.ExteriorCycle!.Edges, edge => Assert.True(edge.Segment.SourceId < 100));
    }

    [Fact]
    public void KeepsTessellatedCurvedShellAndRemovesInteriorBranches()
    {
        const long curvedWallId = 42;
        List<TopologyInputSegment> segments = InputRegularPolygon(curvedWallId, 5000, 5000, 4000, 32);
        segments.Add(Input(100, 9000, 5000, 5000, 5000, false));
        segments.Add(Input(101, 5000, 9000, 5000, 5000, false));

        TopologyBuildResult result = TopologyBuilder.Build(segments, Options(), static (_, _, _) => true);

        Assert.NotNull(result.ExteriorCycle);
        Assert.Equal(32, result.ExteriorCycle!.Edges.Count);
        Assert.All(result.ExteriorCycle.Edges, edge => Assert.Equal(curvedWallId, edge.Segment.SourceId));
        Assert.Equal([curvedWallId], result.ExteriorCycle.Edges
            .Select(static edge => edge.Segment.SourceId)
            .Distinct());
    }

    [Fact]
    public void ResultDoesNotDependOnInputOrder()
    {
        List<TopologyInputSegment> source = [.. ConcaveUShape()];
        string expected = CycleSignature(TopologyBuilder.Build(source, Options(), static (_, _, _) => true).ExteriorCycle!);

        for (int seed = 0; seed < 20; seed++)
        {
            var random = new Random(seed);
            List<TopologyInputSegment> shuffled = [.. source.OrderBy(_ => random.Next())];
            TopologyCycle cycle = TopologyBuilder.Build(shuffled, Options(), static (_, _, _) => true).ExteriorCycle!;
            Assert.Equal(expected, CycleSignature(cycle));
        }
    }

    [Fact]
    public void GapBridgeDonorDoesNotDependOnInputOrder()
    {
        List<TopologyInputSegment> source =
        [
            Input(0, 0, 0, 4000, 0),
            Input(1, 5200, 0, 9200, 0),
            Input(2, 9200, 0, 9200, 4000),
            Input(3, 9200, 4000, 0, 4000),
            Input(4, 0, 4000, 0, 0),
        ];
        string expected = DetailedCycleSignature(
            TopologyBuilder.Build(source, Options(), OutsideRectangleWithEqualGap).ExteriorCycle!);

        for (int seed = 0; seed < 20; seed++)
        {
            var random = new Random(seed);
            List<TopologyInputSegment> shuffled = [.. source.OrderBy(_ => random.Next())];
            TopologyCycle cycle = TopologyBuilder.Build(shuffled, Options(), OutsideRectangleWithEqualGap).ExteriorCycle!;
            Assert.Equal(expected, DetailedCycleSignature(cycle));
        }
    }

    private static TopologyBuildOptions Options() => new(300, 1500, 300);

    private static TopologySegment Segment(long id, double startX, double startY, double endX, double endY)
    {
        TopologyPoint direction = new(endX - startX, endY - startY);
        TopologyPoint perpendicular = new(-direction.Y, direction.X);
        return new TopologySegment(id, new TopologyPoint(startX, startY), new TopologyPoint(endX, endY), perpendicular, 100);
    }

    private static TopologyInputSegment Input(long id, double startX, double startY, double endX, double endY, bool isPerimeter = true) =>
        new(Segment(id, startX, startY, endX, endY), isPerimeter);

    private static List<TopologyInputSegment> InputRectangle() => new()
    {
        Input(0, 0, 0, 4000, 0),
        Input(1, 4000, 0, 4000, 3000),
        Input(2, 4000, 3000, 0, 3000),
        Input(3, 0, 3000, 0, 0),
    };

    private static List<TopologyInputSegment> ConcaveUShape() => new()
    {
        Input(0, 0, 0, 6000, 0),
        Input(1, 6000, 0, 6000, 5000),
        Input(2, 6000, 5000, 4000, 5000),
        Input(3, 4000, 5000, 4000, 2000),
        Input(4, 4000, 2000, 2000, 2000),
        Input(5, 2000, 2000, 2000, 5000),
        Input(6, 2000, 5000, 0, 5000),
        Input(7, 0, 5000, 0, 0),
    };

    private static List<TopologyInputSegment> InputStar(long firstId, double centerX, double centerY, double outerRadius, double innerRadius, int pointCount)
    {
        var points = new List<TopologyPoint>(pointCount);

        for (int index = 0; index < pointCount; index++)
        {
            double angle = (Math.PI * 2 * index) / pointCount;
            double radius = index % 2 == 0 ? outerRadius : innerRadius;
            points.Add(new TopologyPoint(
                centerX + (Math.Cos(angle) * radius),
                centerY + (Math.Sin(angle) * radius)));
        }

        return InputPolygon(firstId, points);
    }

    private static List<TopologyInputSegment> InputRegularPolygon(long firstId, double centerX, double centerY, double radius, int pointCount)
    {
        var points = new List<TopologyPoint>(pointCount);

        for (int index = 0; index < pointCount; index++)
        {
            double angle = (Math.PI * 2 * index) / pointCount;
            points.Add(new TopologyPoint(
                centerX + (Math.Cos(angle) * radius),
                centerY + (Math.Sin(angle) * radius)));
        }

        return InputPolygonWithSharedSource(firstId, points);
    }

    private static List<TopologyInputSegment> InputPolygon(long firstId, IReadOnlyList<TopologyPoint> points)
    {
        var segments = new List<TopologyInputSegment>(points.Count);

        for (int index = 0; index < points.Count; index++)
        {
            TopologyPoint start = points[index];
            TopologyPoint end = points[(index + 1) % points.Count];
            segments.Add(Input(firstId + index, start.X, start.Y, end.X, end.Y));
        }

        return segments;
    }


    private static List<TopologyInputSegment> InputPolygonWithSharedSource(long sourceId, IReadOnlyList<TopologyPoint> points)
    {
        var segments = new List<TopologyInputSegment>(points.Count);

        for (int index = 0; index < points.Count; index++)
        {
            TopologyPoint start = points[index];
            TopologyPoint end = points[(index + 1) % points.Count];
            segments.Add(Input(sourceId, start.X, start.Y, end.X, end.Y));
        }

        return segments;
    }

    private static string CycleSignature(TopologyCycle cycle) =>
        string.Join(",", cycle.Edges.Select(static edge => edge.Segment.SourceId));

    private static string DetailedCycleSignature(TopologyCycle cycle) =>
        string.Join(",", cycle.Edges.Select(static edge =>
            $"{edge.Segment.SourceId}:{edge.Start.X},{edge.Start.Y}-{edge.End.X},{edge.End.Y}"));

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

    private static bool OutsideRectangleWithEqualGap(TopologyPoint point, TopologyPoint normal, double halfWidth)
    {
        TopologyPoint probe = point + (normal * (halfWidth + 300));
        return probe.X < 0 || probe.Y < 0 || probe.X > 9200 || probe.Y > 4000;
    }
}
