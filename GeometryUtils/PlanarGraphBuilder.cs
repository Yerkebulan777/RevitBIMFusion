namespace GeometryUtils;

internal static class PlanarGraphBuilder
{
    private sealed class SegmentState(TopologyInputSegment input)
    {
        public TopologyInputSegment Input { get; } = input;

        public List<double> Parameters { get; } = [0, 1];
    }

    private sealed class AtomicEdge(TopologyInputSegment input, TopologyPoint start, TopologyPoint end, PlanarEdgeProvenance provenance)
    {
        public TopologyInputSegment Input { get; } = input;

        public TopologyPoint Start { get; } = start;

        public TopologyPoint End { get; } = end;

        public PlanarEdgeProvenance Provenance { get; } = provenance;
    }

    private sealed class NodeIndex(double tolerance)
    {
        private readonly Dictionary<(long X, long Y), List<PlanarNode>> _buckets = new();

        public List<PlanarNode> Nodes { get; } = new();

        public PlanarNode GetOrCreate(TopologyPoint point)
        {
            (long x, long y) = GetBucket(point);

            for (long offsetX = -1; offsetX <= 1; offsetX++)
            {
                for (long offsetY = -1; offsetY <= 1; offsetY++)
                {
                    if (!_buckets.TryGetValue((x + offsetX, y + offsetY), out List<PlanarNode>? bucket))
                    {
                        continue;
                    }

                    PlanarNode? existing = bucket.FirstOrDefault(node => node.Point.DistanceTo(point) <= tolerance);

                    if (existing is not null)
                    {
                        return existing;
                    }
                }
            }

            var created = new PlanarNode(point, Nodes.Count);
            Nodes.Add(created);

            if (!_buckets.TryGetValue((x, y), out List<PlanarNode>? target))
            {
                target = new List<PlanarNode>();
                _buckets.Add((x, y), target);
            }

            target.Add(created);
            return created;
        }

        private (long X, long Y) GetBucket(TopologyPoint point) => (
            (long)Math.Floor(point.X / tolerance),
            (long)Math.Floor(point.Y / tolerance));
    }

    public static PlanarGraph Build(IReadOnlyList<TopologyInputSegment> input, TopologyBuildOptions options)
    {
        var states = input.Select(static segment => new SegmentState(segment)).ToArray();
        var stats = new PlanarGraphStats();
        AddAllPairEvents(states, options, stats);
        List<AtomicEdge> atomicEdges = CreateAtomicEdges(states, options);
        return CreateGraph(atomicEdges, options, stats);
    }

    // Broad phase: сортировка по minX + отсечение по габаритам. Габарит расширен на
    // VertexMergeTolerance — ровно на столько сегмент «дотягивается» за свой торец в AddPairEvents,
    // поэтому непересекающиеся расширенные габариты не могут дать ни пересечения, ни контакта.
    // Точная проверка симметрична по аргументам, поэтому порядок обхода на результат не влияет.
    // ponytail: у плана из параллельных длинных стен вырождается обратно в O(n²) — тогда нужен
    // uniform grid по ячейкам, а не одномерная развёртка.
    private static void AddAllPairEvents(SegmentState[] states, TopologyBuildOptions options, PlanarGraphStats stats)
    {
        double margin = options.VertexMergeTolerance;
        double[] minX = new double[states.Length];
        double[] maxX = new double[states.Length];
        double[] minY = new double[states.Length];
        double[] maxY = new double[states.Length];
        int[] order = Enumerable.Range(0, states.Length).ToArray();

        for (int index = 0; index < states.Length; index++)
        {
            TopologySegment segment = states[index].Input.Segment;
            minX[index] = Math.Min(segment.Start.X, segment.End.X) - margin;
            maxX[index] = Math.Max(segment.Start.X, segment.End.X) + margin;
            minY[index] = Math.Min(segment.Start.Y, segment.End.Y) - margin;
            maxY[index] = Math.Max(segment.Start.Y, segment.End.Y) + margin;
        }

        Array.Sort(order, (left, right) => minX[left].CompareTo(minX[right]));

        for (int left = 0; left < order.Length; left++)
        {
            int leftIndex = order[left];

            for (int right = left + 1; right < order.Length; right++)
            {
                int rightIndex = order[right];

                if (minX[rightIndex] > maxX[leftIndex])
                {
                    break;
                }

                if (minY[rightIndex] <= maxY[leftIndex] && minY[leftIndex] <= maxY[rightIndex])
                {
                    AddPairEvents(states[leftIndex], states[rightIndex], options, stats);
                }
            }
        }
    }

    private static void AddPairEvents(SegmentState left, SegmentState right, TopologyBuildOptions options, PlanarGraphStats stats)
    {
        TopologySegment leftSegment = left.Input.Segment;
        TopologySegment rightSegment = right.Input.Segment;
        TopologyPoint leftDirection = leftSegment.End - leftSegment.Start;
        TopologyPoint rightDirection = rightSegment.End - rightSegment.Start;
        double denominator = leftDirection.Cross(rightDirection);
        double lineTolerance = Math.Max(options.GeometryEpsilon, options.VertexMergeTolerance / 300.0);

        if (Math.Abs(denominator) <= options.GeometryEpsilon)
        {
            if (DistanceToLine(rightSegment.Start, leftSegment.Start, leftDirection.Normalize()) > lineTolerance)
            {
                stats.RejectedContacts++;
                return;
            }

            AddCollinearParameters(left, right, options.GeometryEpsilon);
            return;
        }

        TopologyPoint delta = rightSegment.Start - leftSegment.Start;
        double leftParameter = delta.Cross(rightDirection) / denominator;
        double rightParameter = delta.Cross(leftDirection) / denominator;
        double leftExtension = options.VertexMergeTolerance / leftSegment.Length;
        double rightExtension = options.VertexMergeTolerance / rightSegment.Length;
        bool leftNear = leftParameter >= -leftExtension && leftParameter <= 1 + leftExtension;
        bool rightNear = rightParameter >= -rightExtension && rightParameter <= 1 + rightExtension;

        if (!leftNear || !rightNear)
        {
            stats.RejectedContacts++;
            return;
        }

        bool leftInside = leftParameter >= 0 && leftParameter <= 1;
        bool rightInside = rightParameter >= 0 && rightParameter <= 1;
        left.Parameters.Add(leftParameter);
        right.Parameters.Add(rightParameter);

        if (leftInside && rightInside)
        {
            stats.Intersections++;
        }
        else
        {
            stats.AcceptedContacts++;
        }
    }

    private static void AddCollinearParameters(SegmentState left, SegmentState right, double epsilon)
    {
        TopologySegment leftSegment = left.Input.Segment;
        TopologySegment rightSegment = right.Input.Segment;
        TopologyPoint leftDirection = leftSegment.End - leftSegment.Start;
        TopologyPoint rightDirection = rightSegment.End - rightSegment.Start;
        double leftLengthSquared = leftDirection.Dot(leftDirection);
        double rightLengthSquared = rightDirection.Dot(rightDirection);
        double rightStartOnLeft = (rightSegment.Start - leftSegment.Start).Dot(leftDirection) / leftLengthSquared;
        double rightEndOnLeft = (rightSegment.End - leftSegment.Start).Dot(leftDirection) / leftLengthSquared;
        double leftStartOnRight = (leftSegment.Start - rightSegment.Start).Dot(rightDirection) / rightLengthSquared;
        double leftEndOnRight = (leftSegment.End - rightSegment.Start).Dot(rightDirection) / rightLengthSquared;

        AddIfInside(left.Parameters, rightStartOnLeft, epsilon);
        AddIfInside(left.Parameters, rightEndOnLeft, epsilon);
        AddIfInside(right.Parameters, leftStartOnRight, epsilon);
        AddIfInside(right.Parameters, leftEndOnRight, epsilon);
    }

    private static void AddIfInside(List<double> parameters, double value, double epsilon)
    {
        if (value >= -epsilon && value <= 1 + epsilon)
        {
            parameters.Add(Math.Max(0, Math.Min(1, value)));
        }
    }

    private static List<AtomicEdge> CreateAtomicEdges(IReadOnlyList<SegmentState> states, TopologyBuildOptions options)
    {
        var result = new List<AtomicEdge>();

        foreach (SegmentState state in states)
        {
            TopologySegment segment = state.Input.Segment;
            TopologyPoint direction = segment.End - segment.Start;
            state.Parameters.Sort();
            var parameters = new List<double>(state.Parameters.Count);

            foreach (double parameter in state.Parameters)
            {
                if (parameters.Count == 0 || parameter - parameters[^1] > options.GeometryEpsilon)
                {
                    parameters.Add(parameter);
                }
            }

            for (int index = 0; index < parameters.Count - 1; index++)
            {
                double startParameter = parameters[index];
                double endParameter = parameters[index + 1];
                TopologyPoint start = segment.Start + (direction * startParameter);
                TopologyPoint end = segment.Start + (direction * endParameter);

                if (start.DistanceTo(end) <= options.GeometryEpsilon)
                {
                    continue;
                }

                PlanarEdgeProvenance provenance = startParameter < 0 || endParameter > 1
                    ? PlanarEdgeProvenance.Contact
                    : PlanarEdgeProvenance.Source;
                result.Add(new AtomicEdge(state.Input, start, end, provenance));
            }
        }

        return result;
    }

    private static PlanarGraph CreateGraph(IReadOnlyList<AtomicEdge> atomicEdges, TopologyBuildOptions options, PlanarGraphStats stats)
    {
        double nodeTolerance = Math.Max(options.GeometryEpsilon, options.VertexMergeTolerance / 1000.0);
        var nodeIndex = new NodeIndex(nodeTolerance);
        var edges = new List<PlanarEdge>(atomicEdges.Count);
        var byNodePair = new Dictionary<(int Low, int High), PlanarEdge>();

        foreach (AtomicEdge atomic in atomicEdges)
        {
            PlanarNode start = nodeIndex.GetOrCreate(atomic.Start);
            PlanarNode end = nodeIndex.GetOrCreate(atomic.End);

            if (ReferenceEquals(start, end))
            {
                continue;
            }

            (int low, int high) = start.Index < end.Index
                ? (start.Index, end.Index)
                : (end.Index, start.Index);

            if (byNodePair.TryGetValue((low, high), out PlanarEdge? existing))
            {
                stats.DuplicateEdges++;

                if (IsPreferred(atomic.Input, existing.Input))
                {
                    existing.Active = false;
                    edges.Remove(existing);
                    start.Edges.Remove(existing);
                    end.Edges.Remove(existing);
                    byNodePair.Remove((low, high));
                }
                else
                {
                    continue;
                }
            }

            var edge = new PlanarEdge(atomic.Input, start, end, atomic.Provenance);
            start.Edges.Add(edge);
            end.Edges.Add(edge);
            edges.Add(edge);
            byNodePair.Add((low, high), edge);
        }

        return new PlanarGraph(nodeIndex.Nodes, edges, stats);
    }

    private static bool IsPreferred(TopologyInputSegment candidate, TopologyInputSegment current)
    {
        if (candidate.IsPerimeterCandidate != current.IsPerimeterCandidate)
        {
            return candidate.IsPerimeterCandidate;
        }

        if (Math.Abs(candidate.Segment.HalfWidth - current.Segment.HalfWidth) > double.Epsilon)
        {
            return candidate.Segment.HalfWidth > current.Segment.HalfWidth;
        }

        return candidate.Segment.SourceId < current.Segment.SourceId;
    }

    private static double DistanceToLine(TopologyPoint point, TopologyPoint origin, TopologyPoint direction) =>
        Math.Abs((point - origin).Cross(direction));
}
