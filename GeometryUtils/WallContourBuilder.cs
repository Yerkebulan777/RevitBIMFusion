namespace GeometryUtils;

/// <summary>Соединяет наружные участки стен в один замкнутый контур.</summary>
public static class WallContourBuilder
{
    private sealed record Candidate(
        int Index,
        WallContourSourceSegment Source,
        bool Reverse,
        WallContourEdgeKind ConnectorKind,
        double Gap)
    {
        public TopologyPoint Start => Reverse ? Source.End : Source.Start;

        public TopologyPoint End => Reverse ? Source.Start : Source.End;

        public TopologyPoint Direction => Reverse ? Source.WallDirection.Negate() : Source.WallDirection;
    }

    public static WallContourBuildResult Build(IReadOnlyList<WallContourSourceSegment> segments, double naturalGap, double maxBridgeGap, double geometryTolerance)
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        if (segments.Count == 0)
        {
            return Failure("нет стеновых участков");
        }

        if (segments.Any(segment => !IsValidSource(segment, geometryTolerance)))
        {
            return Failure("найден нулевой участок или ненормализованное направление стены");
        }

        IEnumerable<int> startIndices = Enumerable.Range(0, segments.Count)
            .OrderBy(index => Math.Min(segments[index].Start.X, segments[index].End.X))
            .ThenBy(index => Math.Min(segments[index].Start.Y, segments[index].End.Y))
            .ThenBy(index => segments[index].SourceId)
            .ThenBy(index => index);

        WallContourBuildResult? selected = null;

        foreach (int startIndex in startIndices)
        {
            for (int reverse = 0; reverse <= 1; reverse++)
            {
                WallContourBuildResult? result = TryBuild(segments, startIndex, reverse == 1, naturalGap, maxBridgeGap, geometryTolerance);

                if (result is not null && IsPreferred(result, selected))
                {
                    selected = result;
                }
            }
        }

        return selected ?? Failure("невозможно замкнуть все стеновые участки без самопересечения");
    }

    private static WallContourBuildResult? TryBuild(IReadOnlyList<WallContourSourceSegment> sources, int startIndex, bool reverse, double naturalGap, double maxBridgeGap, double tolerance)
    {
        var used = new bool[sources.Count];
        WallContourSourceSegment startSource = sources[startIndex];
        TopologyPoint first = reverse ? startSource.End : startSource.Start;
        TopologyPoint current = reverse ? startSource.Start : startSource.End;
        TopologyPoint currentDirection = reverse ? startSource.WallDirection.Negate() : startSource.WallDirection;
        var edges = new List<WallContourEdge>(sources.Count * 2);
        edges.Add(CreateWallEdge(startSource, reverse));
        used[startIndex] = true;
        int usedCount = 1;
        int naturalConnections = 0;
        int gapConnections = 0;
        int fallbackConnections = 0;
        double maxConnectorLength = 0;

        while (usedCount < sources.Count)
        {
            List<Candidate> candidates = CreateCandidates(sources, used, current, currentDirection, naturalGap, maxBridgeGap);
            Candidate? selected = candidates.FirstOrDefault(candidate => TryAppendCandidate(edges, candidate, tolerance));

            if (selected is null)
            {
                return null;
            }

            RegisterConnection(selected.ConnectorKind, selected.Gap, ref naturalConnections, ref gapConnections, ref fallbackConnections, ref maxConnectorLength);
            used[selected.Index] = true;
            usedCount++;
            current = selected.End;
            currentDirection = selected.Direction;
        }

        double closingGap = current.DistanceTo(first);
        WallContourEdgeKind closingKind = GetConnectorKind(closingGap, naturalGap, maxBridgeGap);

        if (closingGap > tolerance && !TryAppend(edges, CreateConnector(current, first, closingKind), tolerance, allowFirst: true))
        {
            return null;
        }

        RegisterConnection(closingKind, closingGap, ref naturalConnections, ref gapConnections, ref fallbackConnections, ref maxConnectorLength);
        var stats = new WallContourStats(naturalConnections, gapConnections, fallbackConnections, maxConnectorLength);
        return new WallContourBuildResult(edges, stats, null);
    }

    private static List<Candidate> CreateCandidates(IReadOnlyList<WallContourSourceSegment> sources, IReadOnlyList<bool> used, TopologyPoint current, TopologyPoint currentDirection, double naturalGap, double maxBridgeGap)
    {
        var candidates = new List<Candidate>((sources.Count - used.Count(value => value)) * 2);

        for (int index = 0; index < sources.Count; index++)
        {
            if (used[index])
            {
                continue;
            }

            AddCandidate(candidates, index, sources[index], reverse: false, current, naturalGap, maxBridgeGap);
            AddCandidate(candidates, index, sources[index], reverse: true, current, naturalGap, maxBridgeGap);
        }

        return [.. candidates
            .OrderBy(candidate => candidate.ConnectorKind)
            .ThenBy(candidate => candidate.Gap)
            .ThenBy(candidate => 1 - currentDirection.Dot(candidate.Direction))
            .ThenBy(candidate => candidate.Source.SourceId)
            .ThenBy(candidate => candidate.Index)
            .ThenBy(candidate => candidate.Reverse)];
    }

    private static void AddCandidate(List<Candidate> candidates, int index, WallContourSourceSegment source, bool reverse, TopologyPoint current, double naturalGap, double maxBridgeGap)
    {
        TopologyPoint start = reverse ? source.End : source.Start;
        double gap = current.DistanceTo(start);
        candidates.Add(new Candidate(index, source, reverse, GetConnectorKind(gap, naturalGap, maxBridgeGap), gap));
    }

    private static bool TryAppendCandidate(List<WallContourEdge> edges, Candidate candidate, double tolerance)
    {
        int originalCount = edges.Count;

        if (candidate.Gap > tolerance && !TryAppend(edges, CreateConnector(edges[^1].End, candidate.Start, candidate.ConnectorKind), tolerance, allowFirst: false))
        {
            return false;
        }

        if (TryAppend(edges, CreateWallEdge(candidate.Source, candidate.Reverse), tolerance, allowFirst: false))
        {
            return true;
        }

        if (edges.Count > originalCount)
        {
            edges.RemoveRange(originalCount, edges.Count - originalCount);
        }

        return false;
    }

    private static bool TryAppend(List<WallContourEdge> edges, WallContourEdge candidate, double tolerance, bool allowFirst)
    {
        for (int index = 0; index < edges.Count; index++)
        {
            WallContourEdge existing = edges[index];
            bool adjacent = index == edges.Count - 1 || (allowFirst && index == 0);

            if (adjacent
                && TryGetSharedEndpoint(candidate, existing, tolerance, out TopologyPoint shared, out TopologyPoint candidateOther, out TopologyPoint existingOther))
            {
                TopologyPoint candidateDirection = (candidateOther - shared).Normalize();
                TopologyPoint existingDirection = (existingOther - shared).Normalize();

                if (Math.Abs(candidateDirection.Cross(existingDirection)) <= tolerance
                    && candidateDirection.Dot(existingDirection) > 0)
                {
                    return false;
                }

                continue;
            }

            if (PlanarMath.SegmentsIntersect(candidate.Start, candidate.End, existing.Start, existing.End, tolerance, tolerance))
            {
                return false;
            }
        }

        edges.Add(candidate);
        return true;
    }

    private static bool TryGetSharedEndpoint(WallContourEdge left, WallContourEdge right, double tolerance, out TopologyPoint shared, out TopologyPoint leftOther, out TopologyPoint rightOther)
    {
        if (left.Start.DistanceTo(right.Start) <= tolerance)
        {
            shared = left.Start;
            leftOther = left.End;
            rightOther = right.End;
            return true;
        }

        if (left.Start.DistanceTo(right.End) <= tolerance)
        {
            shared = left.Start;
            leftOther = left.End;
            rightOther = right.Start;
            return true;
        }

        if (left.End.DistanceTo(right.Start) <= tolerance)
        {
            shared = left.End;
            leftOther = left.Start;
            rightOther = right.End;
            return true;
        }

        shared = left.End;
        leftOther = left.Start;
        rightOther = right.Start;
        return left.End.DistanceTo(right.End) <= tolerance;
    }

    private static WallContourEdge CreateWallEdge(WallContourSourceSegment source, bool reverse) => reverse
        ? new WallContourEdge(source.End, source.Start, WallContourEdgeKind.Wall, source.SourceId, source.WallDirection)
        : new WallContourEdge(source.Start, source.End, WallContourEdgeKind.Wall, source.SourceId, source.WallDirection);

    private static WallContourEdge CreateConnector(TopologyPoint start, TopologyPoint end, WallContourEdgeKind kind) =>
        new(start, end, kind, 0, new TopologyPoint(0, 0));

    private static WallContourEdgeKind GetConnectorKind(double gap, double naturalGap, double maxBridgeGap) => gap <= naturalGap
        ? WallContourEdgeKind.NaturalConnector
        : gap <= maxBridgeGap ? WallContourEdgeKind.GapConnector : WallContourEdgeKind.FallbackConnector;

    private static bool IsValidSource(WallContourSourceSegment source, double tolerance) =>
        source.Start.DistanceTo(source.End) > tolerance
        && Math.Abs(source.WallDirection.Length - 1) <= Math.Max(tolerance, 1e-9);

    private static bool IsPreferred(WallContourBuildResult candidate, WallContourBuildResult? current)
    {
        if (current is null)
        {
            return true;
        }

        return candidate.Stats.FallbackConnections != current.Stats.FallbackConnections
            ? candidate.Stats.FallbackConnections < current.Stats.FallbackConnections
            : candidate.Stats.GapConnections != current.Stats.GapConnections
                ? candidate.Stats.GapConnections < current.Stats.GapConnections
                : candidate.Stats.MaxConnectorLength < current.Stats.MaxConnectorLength;
    }

    private static void RegisterConnection(WallContourEdgeKind kind, double length, ref int natural, ref int gap, ref int fallback, ref double maxLength)
    {
        if (kind == WallContourEdgeKind.NaturalConnector)
        {
            natural++;
        }
        else if (kind == WallContourEdgeKind.GapConnector)
        {
            gap++;
        }
        else
        {
            fallback++;
        }

        maxLength = Math.Max(maxLength, length);
    }

    private static WallContourBuildResult Failure(string reason) =>
        new([], new WallContourStats(0, 0, 0, 0), reason);
}
