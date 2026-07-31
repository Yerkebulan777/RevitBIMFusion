namespace AutoDimensionTopology;

internal static class TopologyFaceFinder
{
    private const double AngleEpsilon = 1e-9;

    private readonly struct HalfEdgeKey : IEquatable<HalfEdgeKey>
    {
        public HalfEdgeKey(PlanarEdge edge, PlanarNode start)
        {
            Edge = edge;
            Start = start;
        }

        public PlanarEdge Edge { get; }

        public PlanarNode Start { get; }

        public bool Equals(HalfEdgeKey other) => ReferenceEquals(Edge, other.Edge) && ReferenceEquals(Start, other.Start);

        public override bool Equals(object? obj) => obj is HalfEdgeKey other && Equals(other);

        public override int GetHashCode() => unchecked((Edge.GetHashCode() * 397) ^ Start.GetHashCode());
    }

    internal sealed class OrientedPlanarEdge(PlanarEdge edge, PlanarNode start, PlanarNode end)
    {
        public PlanarEdge Edge { get; } = edge;

        public PlanarNode Start { get; } = start;

        public PlanarNode End { get; } = end;
    }

    internal sealed class FaceCycle(IReadOnlyList<OrientedPlanarEdge> edges, double area, double perimeterCandidateLength)
    {
        public IReadOnlyList<OrientedPlanarEdge> Edges { get; } = edges;

        public double Area { get; } = area;

        public double PerimeterCandidateLength { get; } = perimeterCandidateLength;

        public long MinSourceId { get; } = edges.Min(static edge => edge.Edge.Input.Segment.SourceId);
    }

    internal sealed class FaceSearchStats
    {
        public int Degree1BeforePrune { get; set; }

        public int PrunedEdges { get; set; }

        public int RemovedGraphBridges { get; set; }

        public int AddedGapBridges { get; set; }

        public int FaceCount { get; set; }

        public int CyclicComponents { get; set; }

        public int GridDisagreements { get; set; }
    }

    internal sealed class FaceSearchResult(FaceCycle? exterior, FaceSearchStats stats)
    {
        public FaceCycle? Exterior { get; } = exterior;

        public FaceSearchStats Stats { get; } = stats;

        public TopologyCycle? ToTopologyCycle()
        {
            if (Exterior is null)
            {
                return null;
            }

            var edges = new List<TopologyOrientedEdge>(Exterior.Edges.Count);

            foreach (OrientedPlanarEdge edge in Exterior.Edges)
            {
                var converted = new TopologyOrientedEdge(edge.Edge.Input.Segment, edge.Start.Point, edge.End.Point);

                if (edges.Count > 0 && CanMerge(edges[^1], converted))
                {
                    TopologyOrientedEdge previous = edges[^1];
                    edges[^1] = new TopologyOrientedEdge(previous.Segment, previous.Start, converted.End);
                }
                else
                {
                    edges.Add(converted);
                }
            }

            if (edges.Count > 1 && CanMerge(edges[^1], edges[0]))
            {
                TopologyOrientedEdge last = edges[^1];
                TopologyOrientedEdge first = edges[0];
                edges[0] = new TopologyOrientedEdge(first.Segment, last.Start, first.End);
                edges.RemoveAt(edges.Count - 1);
            }

            return new TopologyCycle(edges, Exterior.Area);
        }

        private static bool CanMerge(TopologyOrientedEdge left, TopologyOrientedEdge right)
        {
            if (left.Segment.SourceId != right.Segment.SourceId)
            {
                return false;
            }

            TopologyPoint leftDirection = (left.End - left.Start).Normalize();
            TopologyPoint rightDirection = (right.End - right.Start).Normalize();
            return Math.Abs(leftDirection.Cross(rightDirection)) <= AngleEpsilon
                && leftDirection.Dot(rightDirection) > 0;
        }
    }

    private sealed class BridgeSearchState(int nodeCount)
    {
        public int[] Discovery { get; } = Enumerable.Repeat(-1, nodeCount).ToArray();

        public int[] Low { get; } = new int[nodeCount];

        public int Time { get; set; }

        public HashSet<PlanarEdge> Bridges { get; } = new();
    }

    public static FaceSearchResult FindExterior(PlanarGraph graph, TopologyBuildOptions options, TopologyOutsideProbe outsideProbe)
    {
        var stats = new FaceSearchStats
        {
            Degree1BeforePrune = graph.Nodes.Count(static node => ActiveDegree(node) == 1)
        };
        stats.AddedGapBridges = AddSafeCollinearGapBridges(graph, options, outsideProbe);
        stats.PrunedEdges = PruneDegreeOneEdges(graph);
        stats.RemovedGraphBridges = RemoveGraphBridges(graph);
        List<FaceCycle> faces = EnumerateFaces(graph, options.GeometryEpsilon);
        stats.FaceCount = faces.Count;
        List<FaceCycle> exteriorFaces = faces.Where(face => face.Area < -options.GeometryEpsilon).ToList();
        stats.CyclicComponents = exteriorFaces.Count;
        FaceCycle? exterior = SelectMainExterior(exteriorFaces);
        stats.GridDisagreements = CountGridDisagreements(exterior, outsideProbe, options);
        return new FaceSearchResult(exterior, stats);
    }

    private static int AddSafeCollinearGapBridges(PlanarGraph graph, TopologyBuildOptions options, TopologyOutsideProbe outsideProbe)
    {
        int added = 0;

        while (true)
        {
            List<PlanarNode> deadEnds = graph.Nodes.Where(static node => ActiveDegree(node) == 1).ToList();
            PlanarNode? selectedLeft = null;
            PlanarNode? selectedRight = null;
            double selectedGap = options.MaxBridgeGap;

            for (int left = 0; left < deadEnds.Count; left++)
            {
                for (int right = left + 1; right < deadEnds.Count; right++)
                {
                    double gap = deadEnds[left].Point.DistanceTo(deadEnds[right].Point);

                    if (gap > selectedGap || !CanBridge(graph, deadEnds[left], deadEnds[right], options, outsideProbe))
                    {
                        continue;
                    }

                    selectedGap = gap;
                    selectedLeft = deadEnds[left];
                    selectedRight = deadEnds[right];
                }
            }

            if (selectedLeft is null || selectedRight is null)
            {
                return added;
            }

            AddBridge(graph, selectedLeft, selectedRight);
            added++;
        }
    }

    private static bool CanBridge(PlanarGraph graph, PlanarNode left, PlanarNode right, TopologyBuildOptions options, TopologyOutsideProbe outsideProbe)
    {
        PlanarEdge? leftEdge = GetSingleActiveEdge(left);
        PlanarEdge? rightEdge = GetSingleActiveEdge(right);

        if (leftEdge is null || rightEdge is null || ReferenceEquals(leftEdge, rightEdge))
        {
            return false;
        }

        TopologyPoint bridge = (right.Point - left.Point).Normalize();
        TopologyPoint leftInward = DirectionFrom(leftEdge, left);
        TopologyPoint rightInward = DirectionFrom(rightEdge, right);
        double lineTolerance = Math.Max(options.GeometryEpsilon, options.VertexMergeTolerance / 300.0);
        bool collinear = !bridge.IsZeroLength()
            && leftInward.Dot(bridge) < 0
            && rightInward.Dot(bridge) > 0
            && DistanceToLine(right.Point, left.Point, leftInward) <= lineTolerance
            && DistanceToLine(left.Point, right.Point, rightInward) <= lineTolerance;

        return collinear
            && !IntersectsActiveEdge(graph, left, right, options.GeometryEpsilon)
            && HasOneOutsideSide(left, right, options, outsideProbe);
    }

    private static bool IntersectsActiveEdge(PlanarGraph graph, PlanarNode left, PlanarNode right, double tolerance)
    {
        foreach (PlanarEdge edge in graph.Edges)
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

    private static bool HasOneOutsideSide(PlanarNode left, PlanarNode right, TopologyBuildOptions options, TopologyOutsideProbe outsideProbe)
    {
        PlanarEdge donor = GetDonor(left, right);
        TopologyPoint gap = right.Point - left.Point;
        TopologyPoint perpendicular = new TopologyPoint(-gap.Y, gap.X).Normalize();
        int samples = Math.Max(1, (int)Math.Ceiling(gap.Length / options.CellSize));
        int plusOutside = 0;
        int minusOutside = 0;

        for (int index = 0; index < samples; index++)
        {
            TopologyPoint point = left.Point + (gap * ((index + 0.5) / samples));

            if (outsideProbe(point, perpendicular, donor.Input.Segment.HalfWidth))
            {
                plusOutside++;
            }

            if (outsideProbe(point, perpendicular.Negate(), donor.Input.Segment.HalfWidth))
            {
                minusOutside++;
            }
        }

        return (plusOutside == samples && minusOutside == 0)
            || (minusOutside == samples && plusOutside == 0);
    }

    private static void AddBridge(PlanarGraph graph, PlanarNode left, PlanarNode right)
    {
        PlanarEdge donor = GetDonor(left, right);
        TopologyPoint direction = (right.Point - left.Point).Normalize();
        var segment = new TopologySegment(
            donor.Input.Segment.SourceId,
            left.Point,
            right.Point,
            new TopologyPoint(-direction.Y, direction.X),
            donor.Input.Segment.HalfWidth);
        var edge = new PlanarEdge(
            new TopologyInputSegment(segment, donor.Input.IsPerimeterCandidate),
            left,
            right,
            PlanarEdgeProvenance.GapBridge);
        left.Edges.Add(edge);
        right.Edges.Add(edge);
        graph.Edges.Add(edge);
    }

    private static PlanarEdge GetDonor(PlanarNode left, PlanarNode right)
    {
        PlanarEdge leftEdge = GetSingleActiveEdge(left)!;
        PlanarEdge rightEdge = GetSingleActiveEdge(right)!;
        return IsPreferredDonor(leftEdge, rightEdge) ? leftEdge : rightEdge;
    }

    private static bool IsPreferredDonor(PlanarEdge candidate, PlanarEdge current)
    {
        if (candidate.Input.IsPerimeterCandidate != current.Input.IsPerimeterCandidate)
        {
            return candidate.Input.IsPerimeterCandidate;
        }

        double candidateWidth = candidate.Input.Segment.HalfWidth;
        double currentWidth = current.Input.Segment.HalfWidth;

        if (Math.Abs(candidateWidth - currentWidth) > double.Epsilon)
        {
            return candidateWidth > currentWidth;
        }

        return candidate.Input.Segment.SourceId < current.Input.Segment.SourceId;
    }

    private static int PruneDegreeOneEdges(PlanarGraph graph)
    {
        var queue = new Queue<PlanarNode>(graph.Nodes.Where(static node => ActiveDegree(node) <= 1));
        int removed = 0;

        while (queue.Count > 0)
        {
            PlanarNode node = queue.Dequeue();
            PlanarEdge? edge = node.Edges.FirstOrDefault(static edge => edge.Active);

            if (edge is null || ActiveDegree(node) > 1)
            {
                continue;
            }

            edge.Active = false;
            removed++;
            PlanarNode neighbor = edge.Other(node);

            if (ActiveDegree(neighbor) <= 1)
            {
                queue.Enqueue(neighbor);
            }
        }

        return removed;
    }

    private static int RemoveGraphBridges(PlanarGraph graph)
    {
        var state = new BridgeSearchState(graph.Nodes.Count);

        foreach (PlanarNode node in graph.Nodes)
        {
            if (state.Discovery[node.Index] < 0 && ActiveDegree(node) > 0)
            {
                FindBridges(node, null, state);
            }
        }

        foreach (PlanarEdge bridge in state.Bridges)
        {
            bridge.Active = false;
        }

        return state.Bridges.Count;
    }

    private static void FindBridges(PlanarNode node, PlanarEdge? parent, BridgeSearchState state)
    {
        state.Discovery[node.Index] = state.Time;
        state.Low[node.Index] = state.Time;
        state.Time++;

        foreach (PlanarEdge edge in node.Edges)
        {
            if (!edge.Active || ReferenceEquals(edge, parent))
            {
                continue;
            }

            PlanarNode neighbor = edge.Other(node);

            if (state.Discovery[neighbor.Index] < 0)
            {
                FindBridges(neighbor, edge, state);
                state.Low[node.Index] = Math.Min(state.Low[node.Index], state.Low[neighbor.Index]);

                if (state.Low[neighbor.Index] > state.Discovery[node.Index])
                {
                    state.Bridges.Add(edge);
                }
            }
            else
            {
                state.Low[node.Index] = Math.Min(state.Low[node.Index], state.Discovery[neighbor.Index]);
            }
        }
    }

    private static List<FaceCycle> EnumerateFaces(PlanarGraph graph, double epsilon)
    {
        var visited = new HashSet<HalfEdgeKey>();
        var faces = new List<FaceCycle>();

        foreach (PlanarEdge edge in graph.Edges)
        {
            if (!edge.Active)
            {
                continue;
            }

            AddFace(edge, edge.Start, visited, faces, epsilon);
            AddFace(edge, edge.End, visited, faces, epsilon);
        }

        return faces;
    }

    private static void AddFace(PlanarEdge edge, PlanarNode start, HashSet<HalfEdgeKey> visited, List<FaceCycle> faces, double epsilon)
    {
        var startKey = new HalfEdgeKey(edge, start);

        if (visited.Contains(startKey))
        {
            return;
        }

        List<OrientedPlanarEdge>? oriented = WalkFace(edge, start, visited);

        if (oriented is null)
        {
            return;
        }

        double area = CalculateArea(oriented);

        if (Math.Abs(area) <= epsilon)
        {
            return;
        }

        double candidateLength = oriented
            .Where(static item => item.Edge.Input.IsPerimeterCandidate)
            .Sum(static item => item.Edge.Length);
        faces.Add(new FaceCycle(oriented, area, candidateLength));
    }

    private static List<OrientedPlanarEdge>? WalkFace(PlanarEdge startEdge, PlanarNode startNode, HashSet<HalfEdgeKey> visited)
    {
        var localVisited = new HashSet<HalfEdgeKey>();
        var oriented = new List<OrientedPlanarEdge>();
        var startKey = new HalfEdgeKey(startEdge, startNode);
        PlanarEdge currentEdge = startEdge;
        PlanarNode currentStart = startNode;

        while (true)
        {
            var key = new HalfEdgeKey(currentEdge, currentStart);

            if (!localVisited.Add(key))
            {
                if (!key.Equals(startKey))
                {
                    return null;
                }

                foreach (HalfEdgeKey visitedKey in localVisited)
                {
                    visited.Add(visitedKey);
                }

                return oriented;
            }

            PlanarNode currentEnd = currentEdge.Other(currentStart);
            oriented.Add(new OrientedPlanarEdge(currentEdge, currentStart, currentEnd));
            PlanarEdge? next = FindNextEdge(currentEnd, currentEdge);

            if (next is null)
            {
                return null;
            }

            currentStart = currentEnd;
            currentEdge = next;
        }
    }

    private static PlanarEdge? FindNextEdge(PlanarNode node, PlanarEdge incoming)
    {
        TopologyPoint reverse = DirectionFrom(incoming, node);
        double reverseAngle = Math.Atan2(reverse.Y, reverse.X);
        PlanarEdge? selected = null;
        double selectedTurn = double.MaxValue;
        double selectedAngle = 0;

        foreach (PlanarEdge candidate in node.Edges)
        {
            if (!candidate.Active || ReferenceEquals(candidate, incoming))
            {
                continue;
            }

            TopologyPoint direction = DirectionFrom(candidate, node);
            double angle = Math.Atan2(direction.Y, direction.X);
            double turn = NormalizeAngle(reverseAngle - angle);

            if (turn < selectedTurn - AngleEpsilon
                || (Math.Abs(turn - selectedTurn) <= AngleEpsilon && IsPreferred(candidate, angle, selected, selectedAngle)))
            {
                selected = candidate;
                selectedTurn = turn;
                selectedAngle = angle;
            }
        }

        return selected;
    }

    private static bool IsPreferred(PlanarEdge candidate, double candidateAngle, PlanarEdge? current, double currentAngle)
    {
        if (current is null || candidateAngle < currentAngle - AngleEpsilon)
        {
            return true;
        }

        if (candidateAngle > currentAngle + AngleEpsilon)
        {
            return false;
        }

        return candidate.Input.Segment.SourceId < current.Input.Segment.SourceId;
    }

    private static FaceCycle? SelectMainExterior(List<FaceCycle> faces)
    {
        FaceCycle? selected = null;

        foreach (FaceCycle face in faces)
        {
            if (selected is null
                || Math.Abs(face.Area) > Math.Abs(selected.Area) + AngleEpsilon
                || (Math.Abs(Math.Abs(face.Area) - Math.Abs(selected.Area)) <= AngleEpsilon
                    && (face.PerimeterCandidateLength > selected.PerimeterCandidateLength + AngleEpsilon
                        || (Math.Abs(face.PerimeterCandidateLength - selected.PerimeterCandidateLength) <= AngleEpsilon
                            && face.MinSourceId < selected.MinSourceId))))
            {
                selected = face;
            }
        }

        return selected is null ? null : NormalizeStart(selected);
    }

    private static FaceCycle NormalizeStart(FaceCycle face)
    {
        int selectedIndex = 0;

        for (int index = 1; index < face.Edges.Count; index++)
        {
            OrientedPlanarEdge candidate = face.Edges[index];
            OrientedPlanarEdge current = face.Edges[selectedIndex];

            if (candidate.Start.Point.X < current.Start.Point.X
                || (candidate.Start.Point.X.Equals(current.Start.Point.X)
                    && (candidate.Start.Point.Y < current.Start.Point.Y
                        || (candidate.Start.Point.Y.Equals(current.Start.Point.Y)
                            && candidate.Edge.Input.Segment.SourceId < current.Edge.Input.Segment.SourceId))))
            {
                selectedIndex = index;
            }
        }

        if (selectedIndex == 0)
        {
            return face;
        }

        var rotated = new List<OrientedPlanarEdge>(face.Edges.Count);

        for (int offset = 0; offset < face.Edges.Count; offset++)
        {
            rotated.Add(face.Edges[(selectedIndex + offset) % face.Edges.Count]);
        }

        return new FaceCycle(rotated, face.Area, face.PerimeterCandidateLength);
    }

    private static int CountGridDisagreements(FaceCycle? exterior, TopologyOutsideProbe outsideProbe, TopologyBuildOptions options)
    {
        if (exterior is null)
        {
            return 0;
        }

        int disagreements = 0;

        foreach (OrientedPlanarEdge edge in exterior.Edges)
        {
            TopologyPoint segment = edge.End.Point - edge.Start.Point;
            TopologyPoint direction = segment.Normalize();
            TopologyPoint outward = new(-direction.Y, direction.X);
            int samples = Math.Max(1, (int)Math.Ceiling(segment.Length / options.CellSize));

            for (int index = 0; index < samples; index++)
            {
                TopologyPoint point = edge.Start.Point + (segment * ((index + 0.5) / samples));

                if (!outsideProbe(point, outward, edge.Edge.Input.Segment.HalfWidth))
                {
                    disagreements++;
                }
            }
        }

        return disagreements;
    }

    private static int ActiveDegree(PlanarNode node) => node.Edges.Count(static edge => edge.Active);

    private static PlanarEdge? GetSingleActiveEdge(PlanarNode node)
    {
        PlanarEdge? found = null;

        foreach (PlanarEdge edge in node.Edges)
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

    private static TopologyPoint DirectionFrom(PlanarEdge edge, PlanarNode start) =>
        (edge.Other(start).Point - start.Point).Normalize();

    private static double CalculateArea(IReadOnlyList<OrientedPlanarEdge> cycle)
    {
        double twiceArea = 0;

        foreach (OrientedPlanarEdge edge in cycle)
        {
            twiceArea += (edge.Start.Point.X * edge.End.Point.Y) - (edge.End.Point.X * edge.Start.Point.Y);
        }

        return twiceArea * 0.5;
    }

    private static double NormalizeAngle(double angle)
    {
        double fullTurn = Math.PI * 2;
        double normalized = angle % fullTurn;
        return normalized < 0 ? normalized + fullTurn : normalized;
    }

    private static double DistanceToLine(TopologyPoint point, TopologyPoint origin, TopologyPoint direction) =>
        Math.Abs((point - origin).Cross(direction));

    private static bool SegmentsIntersect(TopologyPoint leftStart, TopologyPoint leftEnd, TopologyPoint rightStart, TopologyPoint rightEnd, double tolerance)
    {
        TopologyPoint leftVector = leftEnd - leftStart;
        TopologyPoint rightVector = rightEnd - rightStart;
        double denominator = leftVector.Cross(rightVector);

        if (Math.Abs(denominator) <= tolerance)
        {
            TopologyPoint direction = leftVector.Normalize();

            if (DistanceToLine(rightStart, leftStart, direction) > tolerance)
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
