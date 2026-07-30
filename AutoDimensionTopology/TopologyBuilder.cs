namespace AutoDimensionTopology;

/// <summary>Строит внешний цикл из наружных двумерных сегментов.</summary>
public static class TopologyBuilder
{
    private const double AngleEpsilon = 1e-9;

    /// <summary>Строит граф, сшивает только безопасные разрывы и выбирает внешний цикл.</summary>
    public static TopologyBuildResult Build(IReadOnlyList<TopologySegment> segments, TopologyBuildOptions options, TopologyOutsideProbe outsideProbe)
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        if (options is null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        if (outsideProbe is null)
        {
            throw new ArgumentNullException(nameof(outsideProbe));
        }

        ContourGraph graph = BuildGraph(segments, options.VertexMergeTolerance, out int duplicateEdges);
        int degree1BeforePrune = CountDegree1Nodes(graph);
        double minDegree1Gap = MinDegree1Gap(graph);
        int snappedDeadEnds = SnapNearbyDegree1Nodes(graph, options.VertexMergeTolerance);
        int bridgedGaps = BridgeCollinearDeadEnds(graph, options, outsideProbe);
        int prunedEdges = PruneDeadEnds(graph);
        CycleSearchState cycleSearch = FindCycles(graph, options, outsideProbe);
        var stats = new TopologyStats(
            segments.Count,
            duplicateEdges,
            bridgedGaps,
            prunedEdges,
            cycleSearch.FaceCount,
            cycleSearch.Cycles.Count,
            cycleSearch.WalkFailed,
            cycleSearch.ZeroArea,
            cycleSearch.OutsideRejected,
            cycleSearch.Duplicates,
            degree1BeforePrune,
            minDegree1Gap,
            snappedDeadEnds,
            cycleSearch.LargestRejectedEdges,
            cycleSearch.LargestRejectedOutsideOk,
            cycleSearch.LargestRejectedOutsideFail,
            cycleSearch.LargestRejectedAbsArea);

        if (cycleSearch.Cycles.Count == 0)
        {
            return new TopologyBuildResult(null, stats);
        }

        TopologyCycle selected = cycleSearch.Cycles[0];

        for (int index = 1; index < cycleSearch.Cycles.Count; index++)
        {
            if (Math.Abs(cycleSearch.Cycles[index].Area) > Math.Abs(selected.Area))
            {
                selected = cycleSearch.Cycles[index];
            }
        }

        return new TopologyBuildResult(selected, stats);
    }

    private sealed class ContourGraph
    {
        public ContourGraph(List<GraphNode> nodes, List<GraphEdge> edges)
        {
            Nodes = nodes;
            Edges = edges;
        }

        public List<GraphNode> Nodes { get; }

        public List<GraphEdge> Edges { get; }
    }

    private sealed class GraphNode
    {
        public GraphNode(TopologyPoint point, int index)
        {
            Point = point;
            Index = index;
        }

        public TopologyPoint Point { get; }

        public int Index { get; }

        public List<GraphEdge> Edges { get; } = new();
    }

    private sealed class GraphEdge
    {
        public GraphEdge(TopologySegment segment, GraphNode start, GraphNode end)
        {
            Segment = segment;
            Start = start;
            End = end;
        }

        public TopologySegment Segment { get; set; }

        public GraphNode Start { get; set; }

        public GraphNode End { get; set; }

        public bool Active { get; set; } = true;

        public GraphNode Other(GraphNode node) => ReferenceEquals(node, Start) ? End : Start;
    }

    private readonly struct HalfEdgeKey : IEquatable<HalfEdgeKey>
    {
        public HalfEdgeKey(GraphEdge edge, GraphNode start)
        {
            Edge = edge;
            Start = start;
        }

        private GraphEdge Edge { get; }

        private GraphNode Start { get; }

        public bool Equals(HalfEdgeKey other) => ReferenceEquals(Edge, other.Edge) && ReferenceEquals(Start, other.Start);

        public override bool Equals(object? obj) => obj is HalfEdgeKey other && Equals(other);

        public override int GetHashCode() => unchecked((Edge.GetHashCode() * 397) ^ Start.GetHashCode());
    }

    private sealed class NodeIndex
    {
        private readonly double _tolerance;
        private readonly Dictionary<(long X, long Y), List<GraphNode>> _buckets = new();

        public NodeIndex(double tolerance)
        {
            _tolerance = tolerance;
        }

        public List<GraphNode> Nodes { get; } = new();

        public GraphNode GetOrCreate(TopologyPoint point)
        {
            (long x, long y) = GetBucket(point);

            for (long offsetX = -1; offsetX <= 1; offsetX++)
            {
                for (long offsetY = -1; offsetY <= 1; offsetY++)
                {
                    if (!_buckets.TryGetValue((x + offsetX, y + offsetY), out List<GraphNode>? bucket))
                    {
                        continue;
                    }

                    foreach (GraphNode node in bucket)
                    {
                        if (node.Point.DistanceTo(point) <= _tolerance)
                        {
                            return node;
                        }
                    }
                }
            }

            var created = new GraphNode(point, Nodes.Count);
            Nodes.Add(created);

            if (!_buckets.TryGetValue((x, y), out List<GraphNode>? targetBucket))
            {
                targetBucket = new List<GraphNode>();
                _buckets.Add((x, y), targetBucket);
            }

            targetBucket.Add(created);
            return created;
        }

        private (long X, long Y) GetBucket(TopologyPoint point) => (
            (long)Math.Floor(point.X / _tolerance),
            (long)Math.Floor(point.Y / _tolerance));
    }

    private sealed class OrientedEdge
    {
        public OrientedEdge(GraphEdge edge, GraphNode start, GraphNode end)
        {
            Edge = edge;
            Start = start;
            End = end;
        }

        public GraphEdge Edge { get; }

        public GraphNode Start { get; }

        public GraphNode End { get; }
    }

    private sealed class CycleSearchState
    {
        public List<TopologyCycle> Cycles { get; } = new();

        public int FaceCount { get; set; }

        public int WalkFailed { get; set; }

        public int ZeroArea { get; set; }

        public int OutsideRejected { get; set; }

        public int Duplicates { get; set; }

        public int LargestRejectedEdges { get; set; }

        public int LargestRejectedOutsideOk { get; set; }

        public int LargestRejectedOutsideFail { get; set; }

        public double LargestRejectedAbsArea { get; set; }
    }

    private static ContourGraph BuildGraph(IReadOnlyList<TopologySegment> segments, double tolerance, out int duplicates)
    {
        var nodeIndex = new NodeIndex(tolerance);
        var edges = new List<GraphEdge>(segments.Count);
        var byNodePair = new Dictionary<(int Low, int High), GraphEdge>(segments.Count);
        duplicates = 0;

        foreach (TopologySegment segment in segments)
        {
            if (segment.Length <= tolerance)
            {
                continue;
            }

            GraphNode start = nodeIndex.GetOrCreate(segment.Start);
            GraphNode end = nodeIndex.GetOrCreate(segment.End);

            if (ReferenceEquals(start, end))
            {
                continue;
            }

            (int Low, int High) key = start.Index < end.Index
                ? (start.Index, end.Index)
                : (end.Index, start.Index);

            if (byNodePair.TryGetValue(key, out GraphEdge? existing))
            {
                duplicates++;

                if (segment.HalfWidth > existing.Segment.HalfWidth)
                {
                    existing.Segment = OrientSegment(segment, existing.Start.Point);
                }

                continue;
            }

            var edge = new GraphEdge(segment, start, end);
            start.Edges.Add(edge);
            end.Edges.Add(edge);
            edges.Add(edge);
            byNodePair.Add(key, edge);
        }

        return new ContourGraph(nodeIndex.Nodes, edges);
    }

    private static TopologySegment OrientSegment(TopologySegment segment, TopologyPoint edgeStart) =>
        segment.Start.DistanceTo(edgeStart) <= segment.End.DistanceTo(edgeStart)
            ? segment
            : new TopologySegment(segment.SourceId, segment.End, segment.Start, segment.Perpendicular.Negate(), segment.HalfWidth);

    private static int PruneDeadEnds(ContourGraph graph)
    {
        var queue = new Queue<GraphNode>();

        foreach (GraphNode node in graph.Nodes)
        {
            if (ActiveDegree(node) <= 1)
            {
                queue.Enqueue(node);
            }
        }

        int removed = 0;

        while (queue.Count > 0)
        {
            GraphNode node = queue.Dequeue();
            GraphEdge? activeEdge = node.Edges.FirstOrDefault(static edge => edge.Active);

            if (activeEdge is null || ActiveDegree(node) > 1)
            {
                continue;
            }

            activeEdge.Active = false;
            removed++;
            GraphNode neighbor = activeEdge.Other(node);

            if (ActiveDegree(neighbor) <= 1)
            {
                queue.Enqueue(neighbor);
            }
        }

        return removed;
    }

    private static int CountDegree1Nodes(ContourGraph graph) => graph.Nodes.Count(static node => ActiveDegree(node) == 1);

    private static double MinDegree1Gap(ContourGraph graph)
    {
        List<GraphNode> deadEnds = graph.Nodes.Where(static node => ActiveDegree(node) == 1).ToList();

        if (deadEnds.Count < 2)
        {
            return double.PositiveInfinity;
        }

        double minGap = double.PositiveInfinity;

        for (int left = 0; left < deadEnds.Count; left++)
        {
            for (int right = left + 1; right < deadEnds.Count; right++)
            {
                if (!CanSnapDegree1Pair(deadEnds[left], deadEnds[right]))
                {
                    continue;
                }

                minGap = Math.Min(minGap, deadEnds[left].Point.DistanceTo(deadEnds[right].Point));
            }
        }

        return minGap;
    }

    private static int SnapNearbyDegree1Nodes(ContourGraph graph, double snapDistance)
    {
        int snapped = 0;

        while (true)
        {
            GraphNode? left = null;
            GraphNode? right = null;
            double bestGap = snapDistance;
            List<GraphNode> deadEnds = graph.Nodes.Where(static node => ActiveDegree(node) == 1).ToList();

            for (int i = 0; i < deadEnds.Count; i++)
            {
                for (int j = i + 1; j < deadEnds.Count; j++)
                {
                    if (!CanSnapDegree1Pair(deadEnds[i], deadEnds[j]))
                    {
                        continue;
                    }

                    double gap = deadEnds[i].Point.DistanceTo(deadEnds[j].Point);

                    if (gap <= bestGap)
                    {
                        bestGap = gap;
                        left = deadEnds[i];
                        right = deadEnds[j];
                    }
                }
            }

            if (left is null || right is null)
            {
                return snapped;
            }

            MergeNodes(graph, left, right);
            snapped++;
        }
    }

    private static int BridgeCollinearDeadEnds(ContourGraph graph, TopologyBuildOptions options, TopologyOutsideProbe outsideProbe)
    {
        int bridged = 0;

        while (true)
        {
            List<GraphNode> deadEnds = graph.Nodes.Where(static node => ActiveDegree(node) == 1).ToList();
            GraphNode? left = null;
            GraphNode? right = null;
            double bestGap = options.MaxBridgeGap;

            for (int i = 0; i < deadEnds.Count; i++)
            {
                for (int j = i + 1; j < deadEnds.Count; j++)
                {
                    double gap = deadEnds[i].Point.DistanceTo(deadEnds[j].Point);

                    if (gap > bestGap || !CanBridgeDeadEndPair(graph, deadEnds[i], deadEnds[j], options, outsideProbe))
                    {
                        continue;
                    }

                    bestGap = gap;
                    left = deadEnds[i];
                    right = deadEnds[j];
                }
            }

            if (left is null || right is null)
            {
                return bridged;
            }

            AddBridgeEdge(graph, left, right);
            bridged++;
        }
    }

    private static bool CanBridgeDeadEndPair(ContourGraph graph, GraphNode left, GraphNode right, TopologyBuildOptions options, TopologyOutsideProbe outsideProbe)
    {
        if (!CanSnapDegree1Pair(left, right))
        {
            return false;
        }

        GraphEdge leftEdge = GetSingleActiveEdge(left)!;
        GraphEdge rightEdge = GetSingleActiveEdge(right)!;
        TopologyPoint leftInward = GetOutgoingDirection(leftEdge, left);
        TopologyPoint rightInward = GetOutgoingDirection(rightEdge, right);
        TopologyPoint gap = right.Point - left.Point;
        TopologyPoint bridge = gap.Normalize();

        bool isCollinearGap = !bridge.IsZeroLength()
            && leftInward.Dot(bridge) < 0
            && rightInward.Dot(bridge) > 0
            && DistanceToInfiniteLine(right.Point, left.Point, leftInward) <= options.VertexMergeTolerance
            && DistanceToInfiniteLine(left.Point, right.Point, rightInward) <= options.VertexMergeTolerance;

        return isCollinearGap
            && !HasBridgeIntersection(graph, left, right, options.GeometryEpsilon)
            && HasConsistentOutsideSide(left, right, options, outsideProbe);
    }

    private static bool HasBridgeIntersection(ContourGraph graph, GraphNode left, GraphNode right, double tolerance)
    {
        foreach (GraphEdge edge in graph.Edges)
        {
            if (!edge.Active
                || ReferenceEquals(edge.Start, left)
                || ReferenceEquals(edge.End, left)
                || ReferenceEquals(edge.Start, right)
                || ReferenceEquals(edge.End, right))
            {
                continue;
            }

            if (SegmentsIntersect(left.Point, right.Point, edge.Start.Point, edge.End.Point, tolerance))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasConsistentOutsideSide(GraphNode left, GraphNode right, TopologyBuildOptions options, TopologyOutsideProbe outsideProbe)
    {
        GraphEdge donor = GetBridgeDonor(left, right);
        TopologyPoint gap = right.Point - left.Point;
        TopologyPoint perpendicular = new TopologyPoint(-gap.Y, gap.X).Normalize();
        int samples = Math.Max(1, (int)Math.Ceiling(gap.Length / options.CellSize));
        int plusOutside = 0;
        int minusOutside = 0;

        for (int index = 0; index < samples; index++)
        {
            TopologyPoint point = left.Point + (gap * ((index + 0.5) / samples));

            if (outsideProbe(point, perpendicular, donor.Segment.HalfWidth))
            {
                plusOutside++;
            }

            if (outsideProbe(point, perpendicular.Negate(), donor.Segment.HalfWidth))
            {
                minusOutside++;
            }
        }

        return (plusOutside == samples && minusOutside == 0)
            || (minusOutside == samples && plusOutside == 0);
    }

    private static GraphEdge GetBridgeDonor(GraphNode left, GraphNode right)
    {
        GraphEdge leftEdge = GetSingleActiveEdge(left)!;
        GraphEdge rightEdge = GetSingleActiveEdge(right)!;
        return leftEdge.Segment.Length >= rightEdge.Segment.Length ? leftEdge : rightEdge;
    }

    private static void AddBridgeEdge(ContourGraph graph, GraphNode left, GraphNode right)
    {
        GraphEdge donor = GetBridgeDonor(left, right);
        TopologyPoint direction = (right.Point - left.Point).Normalize();
        var segment = new TopologySegment(
            donor.Segment.SourceId,
            left.Point,
            right.Point,
            new TopologyPoint(-direction.Y, direction.X),
            donor.Segment.HalfWidth);
        var edge = new GraphEdge(segment, left, right);
        left.Edges.Add(edge);
        right.Edges.Add(edge);
        graph.Edges.Add(edge);
    }

    private static bool CanSnapDegree1Pair(GraphNode left, GraphNode right)
    {
        GraphEdge? leftEdge = GetSingleActiveEdge(left);
        GraphEdge? rightEdge = GetSingleActiveEdge(right);
        return leftEdge is not null && rightEdge is not null && !ReferenceEquals(leftEdge, rightEdge);
    }

    private static GraphEdge? GetSingleActiveEdge(GraphNode node)
    {
        GraphEdge? found = null;

        foreach (GraphEdge edge in node.Edges)
        {
            if (!edge.Active)
            {
                continue;
            }

            if (found is not null)
            {
                return null;
            }

            found = edge;
        }

        return found;
    }

    private static void MergeNodes(ContourGraph graph, GraphNode keep, GraphNode remove)
    {
        if (ReferenceEquals(keep, remove))
        {
            return;
        }

        List<GraphEdge> edges = new(remove.Edges);

        foreach (GraphEdge edge in edges)
        {
            if (ReferenceEquals(edge.Start, remove))
            {
                edge.Start = keep;
            }
            else if (ReferenceEquals(edge.End, remove))
            {
                edge.End = keep;
            }

            remove.Edges.Remove(edge);

            if (!keep.Edges.Contains(edge))
            {
                keep.Edges.Add(edge);
            }

            if (ReferenceEquals(edge.Start, edge.End))
            {
                edge.Active = false;
            }
        }

        graph.Nodes.Remove(remove);
    }

    private static int ActiveDegree(GraphNode node) => node.Edges.Count(static edge => edge.Active);

    private static CycleSearchState FindCycles(ContourGraph graph, TopologyBuildOptions options, TopologyOutsideProbe outsideProbe)
    {
        var state = new CycleSearchState();
        var visited = new HashSet<HalfEdgeKey>();

        foreach (GraphEdge edge in graph.Edges)
        {
            if (!edge.Active)
            {
                continue;
            }

            TryAddFace(edge, edge.Start, options, outsideProbe, visited, state);
            TryAddFace(edge, edge.End, options, outsideProbe, visited, state);
        }

        return state;
    }

    private static void TryAddFace(GraphEdge edge, GraphNode start, TopologyBuildOptions options, TopologyOutsideProbe outsideProbe, HashSet<HalfEdgeKey> visited, CycleSearchState state)
    {
        var startKey = new HalfEdgeKey(edge, start);

        if (visited.Contains(startKey))
        {
            return;
        }

        List<OrientedEdge>? oriented = TryWalkFace(edge, start, visited);

        if (oriented is null)
        {
            state.WalkFailed++;
            return;
        }

        state.FaceCount++;
        double area = CalculateArea(oriented);

        if (Math.Abs(area) <= options.GeometryEpsilon)
        {
            state.ZeroArea++;
            return;
        }

        (bool isOutside, int outsideOk, int outsideFail) = EvaluateOutsideCycle(oriented, area, options, outsideProbe);

        if (!isOutside)
        {
            state.OutsideRejected++;

            if (Math.Abs(area) > state.LargestRejectedAbsArea)
            {
                state.LargestRejectedAbsArea = Math.Abs(area);
                state.LargestRejectedEdges = oriented.Count;
                state.LargestRejectedOutsideOk = outsideOk;
                state.LargestRejectedOutsideFail = outsideFail;
            }

            return;
        }

        if (ContainsEquivalentCycle(state.Cycles, oriented))
        {
            state.Duplicates++;
            return;
        }

        var cycleEdges = new List<TopologyOrientedEdge>(oriented.Count);

        foreach (OrientedEdge item in oriented)
        {
            cycleEdges.Add(new TopologyOrientedEdge(item.Edge.Segment, item.Start.Point, item.End.Point));
        }

        state.Cycles.Add(new TopologyCycle(cycleEdges, area));
    }

    private static bool ContainsEquivalentCycle(IReadOnlyList<TopologyCycle> cycles, IReadOnlyList<OrientedEdge> candidate)
    {
        var candidateSegments = new HashSet<TopologySegment>(candidate.Select(static edge => edge.Edge.Segment));

        foreach (TopologyCycle cycle in cycles)
        {
            if (cycle.Edges.Count != candidateSegments.Count)
            {
                continue;
            }

            bool equivalent = cycle.Edges.All(edge => candidateSegments.Contains(edge.Segment));

            if (equivalent)
            {
                return true;
            }
        }

        return false;
    }

    private static List<OrientedEdge>? TryWalkFace(GraphEdge startEdge, GraphNode startNode, HashSet<HalfEdgeKey> visited)
    {
        var localVisited = new HashSet<HalfEdgeKey>();
        var oriented = new List<OrientedEdge>();
        var startKey = new HalfEdgeKey(startEdge, startNode);
        GraphNode currentStart = startNode;
        GraphNode currentEnd = startEdge.Other(startNode);
        GraphEdge currentEdge = startEdge;

        while (true)
        {
            var currentKey = new HalfEdgeKey(currentEdge, currentStart);

            if (!localVisited.Add(currentKey))
            {
                if (!currentKey.Equals(startKey))
                {
                    return null;
                }

                foreach (HalfEdgeKey item in localVisited)
                {
                    visited.Add(item);
                }

                return oriented;
            }

            oriented.Add(new OrientedEdge(currentEdge, currentStart, currentEnd));
            GraphEdge? nextEdge = FindNextFaceEdge(currentEnd, currentEdge);

            if (nextEdge is null)
            {
                return null;
            }

            currentStart = currentEnd;
            currentEnd = nextEdge.Other(currentEnd);
            currentEdge = nextEdge;
        }
    }

    private static GraphEdge? FindNextFaceEdge(GraphNode current, GraphEdge incoming)
    {
        TopologyPoint reverse = GetOutgoingDirection(incoming, current);
        double reverseAngle = Math.Atan2(reverse.Y, reverse.X);
        GraphEdge? selected = null;
        double smallestClockwiseTurn = double.MaxValue;
        double selectedOutgoingAngle = 0;

        foreach (GraphEdge candidate in current.Edges)
        {
            if (!candidate.Active || ReferenceEquals(candidate, incoming))
            {
                continue;
            }

            TopologyPoint direction = GetOutgoingDirection(candidate, current);
            double angle = Math.Atan2(direction.Y, direction.X);
            double clockwiseTurn = NormalizeAngle(reverseAngle - angle);

            if (clockwiseTurn < smallestClockwiseTurn - AngleEpsilon)
            {
                selected = candidate;
                smallestClockwiseTurn = clockwiseTurn;
                selectedOutgoingAngle = angle;
            }
            else if (Math.Abs(clockwiseTurn - smallestClockwiseTurn) <= AngleEpsilon && IsPreferredFaceCandidate(candidate, angle, selected, selectedOutgoingAngle))
            {
                selected = candidate;
                selectedOutgoingAngle = angle;
            }
        }

        return selected;
    }

    private static bool IsPreferredFaceCandidate(GraphEdge candidate, double candidateAngle, GraphEdge? current, double currentAngle)
    {
        if (current is null)
        {
            return true;
        }

        if (candidateAngle < currentAngle - AngleEpsilon)
        {
            return true;
        }

        if (candidateAngle > currentAngle + AngleEpsilon)
        {
            return false;
        }

        return candidate.Segment.SourceId < current.Segment.SourceId;
    }

    private static (bool IsOutside, int OutsideOk, int OutsideFail) EvaluateOutsideCycle(IReadOnlyList<OrientedEdge> cycle, double area, TopologyBuildOptions options, TopologyOutsideProbe outsideProbe)
    {
        int outsideOk = 0;
        int outsideFail = 0;
        double outsideLength = 0;
        double insideLength = 0;

        foreach (OrientedEdge oriented in cycle)
        {
            TopologyPoint direction = GetOutgoingDirection(oriented.Edge, oriented.Start);
            TopologyPoint left = new(-direction.Y, direction.X);
            TopologyPoint outward = area > 0 ? left.Negate() : left;
            TopologyPoint segment = oriented.End.Point - oriented.Start.Point;
            int samples = Math.Max(1, (int)Math.Ceiling(segment.Length / options.CellSize));
            double sampleLength = segment.Length / samples;

            for (int index = 0; index < samples; index++)
            {
                TopologyPoint point = oriented.Start.Point + (segment * ((index + 0.5) / samples));

                if (outsideProbe(point, outward, oriented.Edge.Segment.HalfWidth))
                {
                    outsideOk++;
                    outsideLength += sampleLength;
                }
                else
                {
                    outsideFail++;
                    insideLength += sampleLength;
                }
            }
        }

        return (outsideLength > insideLength, outsideOk, outsideFail);
    }

    private static double CalculateArea(IReadOnlyList<OrientedEdge> cycle)
    {
        double twiceArea = 0;

        for (int index = 0; index < cycle.Count; index++)
        {
            TopologyPoint current = cycle[index].Start.Point;
            TopologyPoint next = cycle[(index + 1) % cycle.Count].Start.Point;
            twiceArea += (current.X * next.Y) - (next.X * current.Y);
        }

        return twiceArea * 0.5;
    }

    private static TopologyPoint GetOutgoingDirection(GraphEdge edge, GraphNode start)
    {
        TopologyPoint direction = (edge.Segment.End - edge.Segment.Start).Normalize();
        return ReferenceEquals(start, edge.Start) ? direction : direction.Negate();
    }

    private static double NormalizeAngle(double angle)
    {
        double fullTurn = Math.PI * 2;
        double normalized = angle % fullTurn;
        return normalized < 0 ? normalized + fullTurn : normalized;
    }

    private static double DistanceToInfiniteLine(TopologyPoint point, TopologyPoint origin, TopologyPoint direction) => Math.Abs((point - origin).Cross(direction));

    private static bool SegmentsIntersect(TopologyPoint leftStart, TopologyPoint leftEnd, TopologyPoint rightStart, TopologyPoint rightEnd, double tolerance)
    {
        TopologyPoint leftVector = leftEnd - leftStart;
        TopologyPoint rightVector = rightEnd - rightStart;
        double denominator = leftVector.Cross(rightVector);

        if (Math.Abs(denominator) < 1e-9)
        {
            TopologyPoint direction = leftVector.Normalize();

            if (DistanceToInfiniteLine(rightStart, leftStart, direction) > tolerance)
            {
                return false;
            }

            double rightStartProjection = (rightStart - leftStart).Dot(direction);
            double rightEndProjection = (rightEnd - leftStart).Dot(direction);
            double overlapStart = Math.Max(0, Math.Min(rightStartProjection, rightEndProjection));
            double overlapEnd = Math.Min(leftVector.Length, Math.Max(rightStartProjection, rightEndProjection));
            return overlapStart <= overlapEnd + tolerance;
        }

        TopologyPoint delta = rightStart - leftStart;
        double leftParameter = delta.Cross(rightVector) / denominator;
        double rightParameter = delta.Cross(leftVector) / denominator;
        double leftTolerance = tolerance / Math.Max(leftVector.Length, tolerance);
        double rightTolerance = tolerance / Math.Max(rightVector.Length, tolerance);
        return leftParameter >= -leftTolerance
            && leftParameter <= 1 + leftTolerance
            && rightParameter >= -rightTolerance
            && rightParameter <= 1 + rightTolerance;
    }
}
