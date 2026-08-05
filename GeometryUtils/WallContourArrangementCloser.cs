namespace GeometryUtils;

/// <summary>Замыкает внешний контур по пересечениям удлинённых осей стен.</summary>
public static class WallContourArrangementCloser
{
    /// <summary>Строит внешний контур по пересечениям осей, удлинённых на заданное расстояние.</summary>
    public static WallContourBuildResult? TryClose(IReadOnlyList<WallContourSourceSegment> segments, double maxExtension, double tolerance, double minTurnSin)
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        if (segments.Count < 3)
        {
            return null;
        }

        List<OrientedSegment> oriented = OrientSegments(segments, tolerance);
        if (oriented.Count < 3)
        {
            return null;
        }

        var vertices = new List<TopologyPoint>();
        var segmentVertices = new List<List<int>>(oriented.Count);
        foreach (OrientedSegment segment in oriented)
        {
            segmentVertices.Add(
            [
                FindOrAddVertex(vertices, segment.Start, tolerance),
                FindOrAddVertex(vertices, segment.End, tolerance)
            ]);
        }

        var thresholds = new ArrangementThresholds(maxExtension, tolerance, minTurnSin);
        AddIntersections(new IntersectionContext(oriented, vertices, segmentVertices, thresholds));
        List<GraphEdge> graphEdges = BuildGraphEdges(oriented, vertices, segmentVertices, tolerance);
        if (graphEdges.Count < 3)
        {
            return null;
        }

        List<DirectedEdge>? cycle = WalkOuterCycle(vertices, graphEdges);
        if (cycle is null)
        {
            return null;
        }

        List<WallContourEdge> edges = cycle
            .Select(edge => new WallContourEdge(
                vertices[edge.From],
                vertices[edge.To],
                WallContourEdgeKind.Wall,
                graphEdges[edge.EdgeIndex].Source.SourceId,
                graphEdges[edge.EdgeIndex].Source.WallDirection))
            .ToList();

        return new WallContourBuildResult(edges, new WallContourStats(0, 0, 0), FailureReason: null, [], []);
    }

    private static List<OrientedSegment> OrientSegments(IReadOnlyList<WallContourSourceSegment> segments, double tolerance)
    {
        var oriented = new List<OrientedSegment>(segments.Count);
        foreach (WallContourSourceSegment source in segments)
        {
            TopologyPoint vector = source.End - source.Start;
            double length = vector.Length;
            if (length <= tolerance)
            {
                continue;
            }

            oriented.Add(new OrientedSegment(source, source.Start, source.End, vector / length, length));
        }

        return oriented;
    }

    private static void AddIntersections(IntersectionContext context)
    {
        for (int i = 0; i < context.Segments.Count; i++)
        {
            OrientedSegment left = context.Segments[i];
            for (int j = i + 1; j < context.Segments.Count; j++)
            {
                OrientedSegment right = context.Segments[j];
                TopologyPoint? hit = PlanarMath.LineIntersection(
                    left.Start, left.Direction, right.Start, right.Direction, context.Thresholds.MinTurnSin);
                if (hit is null
                    || !IsWithinExtendedRange(
                        left, hit.Value, context.Thresholds.MaxExtension, context.Thresholds.Tolerance)
                    || !IsWithinExtendedRange(
                        right, hit.Value, context.Thresholds.MaxExtension, context.Thresholds.Tolerance))
                {
                    continue;
                }

                int vertexId = FindOrAddVertex(context.Vertices, hit.Value, context.Thresholds.Tolerance);
                AddUnique(context.SegmentVertices[i], vertexId);
                AddUnique(context.SegmentVertices[j], vertexId);
            }
        }
    }

    private static bool IsWithinExtendedRange(OrientedSegment segment, TopologyPoint point, double maxExtension, double tolerance)
    {
        double parameter = (point - segment.Start).Dot(segment.Direction);
        return parameter >= -maxExtension - tolerance
            && parameter <= segment.Length + maxExtension + tolerance;
    }

    private static int FindOrAddVertex(List<TopologyPoint> vertices, TopologyPoint point, double tolerance)
    {
        for (int i = 0; i < vertices.Count; i++)
        {
            if (vertices[i].DistanceTo(point) <= tolerance)
            {
                return i;
            }
        }

        vertices.Add(point);
        return vertices.Count - 1;
    }

    private static void AddUnique(List<int> vertexIds, int vertexId)
    {
        if (!vertexIds.Contains(vertexId))
        {
            vertexIds.Add(vertexId);
        }
    }

    private static List<GraphEdge> BuildGraphEdges(IReadOnlyList<OrientedSegment> segments, IReadOnlyList<TopologyPoint> vertices, IReadOnlyList<List<int>> segmentVertices, double tolerance)
    {
        var edges = new List<GraphEdge>();
        var vertexPairs = new HashSet<(int Min, int Max)>();
        for (int i = 0; i < segments.Count; i++)
        {
            OrientedSegment segment = segments[i];
            List<int> ordered = segmentVertices[i]
                .OrderBy(vertexId => (vertices[vertexId] - segment.Start).Dot(segment.Direction))
                .ToList();

            for (int j = 0; j < ordered.Count - 1; j++)
            {
                int first = ordered[j];
                int second = ordered[j + 1];
                if (vertices[first].DistanceTo(vertices[second]) <= tolerance)
                {
                    continue;
                }

                (int Min, int Max) pair = first < second ? (first, second) : (second, first);
                if (vertexPairs.Add(pair))
                {
                    edges.Add(new GraphEdge(first, second, segment.Source));
                }
            }
        }

        return edges;
    }

    private static List<DirectedEdge>? WalkOuterCycle(IReadOnlyList<TopologyPoint> vertices, IReadOnlyList<GraphEdge> edges)
    {
        List<List<int>> adjacency = BuildAdjacency(vertices.Count, edges);
        int start = Enumerable.Range(0, vertices.Count)
            .Where(vertexId => adjacency[vertexId].Count > 0)
            .OrderBy(vertexId => vertices[vertexId].X)
            .ThenBy(vertexId => vertices[vertexId].Y)
            .First();

        // Намеренно берём максимальный Atan2: из leftmost-вершины так начинается внешний,
        // а не малый внутренний обход по искусственным пересечениям удлинений.
        int? firstEdge = adjacency[start]
            .OrderByDescending(edgeIndex => PolarAngle(vertices[start], vertices[OtherVertex(edges[edgeIndex], start)]))
            .ThenBy(edgeIndex => edgeIndex)
            .Cast<int?>()
            .FirstOrDefault();
        if (firstEdge is null)
        {
            return null;
        }

        var cycle = new List<DirectedEdge>();
        var usedEdges = new HashSet<int>();
        var visitedVertices = new HashSet<int> { start };
        var walkContext = new WalkContext(vertices, edges, adjacency, usedEdges);
        int current = start;
        int edgeIndex = firstEdge.Value;

        // Неориентированное ребро используется один раз; обход ограничен числом рёбер графа.
        for (int step = 0; step < edges.Count + 2; step++)
        {
            int next = OtherVertex(edges[edgeIndex], current);
            cycle.Add(new DirectedEdge(current, next, edgeIndex));
            usedEdges.Add(edgeIndex);

            if (next == start)
            {
                return cycle.Count >= 3 ? cycle : null;
            }

            if (!visitedVertices.Add(next))
            {
                return null;
            }

            TopologyPoint previousDirection = (vertices[next] - vertices[current]).Normalize();
            int? nextEdge = ChooseNextEdge(next, previousDirection, walkContext);
            if (nextEdge is null)
            {
                return null;
            }

            current = next;
            edgeIndex = nextEdge.Value;
        }

        return null;
    }

    private static List<List<int>> BuildAdjacency(int vertexCount, IReadOnlyList<GraphEdge> edges)
    {
        var adjacency = new List<List<int>>(vertexCount);
        for (int i = 0; i < vertexCount; i++)
        {
            adjacency.Add([]);
        }

        for (int i = 0; i < edges.Count; i++)
        {
            adjacency[edges[i].First].Add(i);
            adjacency[edges[i].Second].Add(i);
        }

        return adjacency;
    }

    private static int? ChooseNextEdge(int current, TopologyPoint previousDirection, WalkContext context)
    {
        return context.Adjacency[current]
            .Where(edgeIndex => !context.UsedEdges.Contains(edgeIndex))
            .Select(edgeIndex =>
            {
                TopologyPoint nextDirection =
                    (context.Vertices[OtherVertex(context.Edges[edgeIndex], current)] - context.Vertices[current]).Normalize();
                return new TurnCandidate(
                    edgeIndex,
                    previousDirection.Cross(nextDirection),
                    Math.Abs(previousDirection.Dot(nextDirection)));
            })
            .OrderByDescending(candidate => candidate.Cross)
            .ThenBy(candidate => candidate.AbsoluteDot)
            .ThenBy(candidate => candidate.EdgeIndex)
            .Select(candidate => (int?)candidate.EdgeIndex)
            .FirstOrDefault();
    }

    private static int OtherVertex(GraphEdge edge, int vertexId) =>
        edge.First == vertexId ? edge.Second : edge.First;

    private static double PolarAngle(TopologyPoint from, TopologyPoint to) =>
        Math.Atan2(to.Y - from.Y, to.X - from.X);

    private sealed record OrientedSegment(WallContourSourceSegment Source, TopologyPoint Start, TopologyPoint End, TopologyPoint Direction, double Length);

    private sealed record ArrangementThresholds(double MaxExtension, double Tolerance, double MinTurnSin);

    private sealed record IntersectionContext(IReadOnlyList<OrientedSegment> Segments, List<TopologyPoint> Vertices, IReadOnlyList<List<int>> SegmentVertices, ArrangementThresholds Thresholds);

    private sealed record WalkContext(IReadOnlyList<TopologyPoint> Vertices, IReadOnlyList<GraphEdge> Edges, IReadOnlyList<List<int>> Adjacency, HashSet<int> UsedEdges);

    private sealed record GraphEdge(int First, int Second, WallContourSourceSegment Source);

    private readonly record struct DirectedEdge(int From, int To, int EdgeIndex);

    private readonly record struct TurnCandidate(int EdgeIndex, double Cross, double AbsoluteDot);
}
