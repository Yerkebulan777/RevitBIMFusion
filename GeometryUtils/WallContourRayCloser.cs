namespace GeometryUtils;

/// <summary>
/// Строит стороны периметрального контура из осевых участков стен.
/// Пайплайн: ориентация → цепочка по ближайшему торцу → сопряжение углов → рёбра.
/// </summary>
public static class WallContourRayCloser
{
    private const double ParallelEpsilon = 1e-9;

    /// <summary>
    /// Собрать валидные стороны контура (оба угла найдены). Висящие участки в <see cref="WallContourBuildResult.Edges"/> не входят.
    /// </summary>
    /// <param name="segments">Слитые коллинеарные осевые участки.</param>
    /// <param name="maxExtension">Допуск удлинения/обрезки до точки пересечения.</param>
    /// <param name="naturalGap">Продление ≤ порога считается natural в статистике.</param>
    /// <param name="tolerance">Допуск нулевой длины.</param>
    /// <param name="minTurnSin">Мин. |sin| угла между соседями; |sin| ≥ порога → поворот в [30°, 150°] при 0.5.</param>
    public static WallContourBuildResult Close(
        IReadOnlyList<WallContourSourceSegment> segments,
        double maxExtension,
        double naturalGap,
        double tolerance,
        double minTurnSin)
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        if (segments.Count < 3)
        {
            return Failure("меньше трёх стеновых участков");
        }

        List<OrientedSegment> oriented = OrientSegments(segments, tolerance);

        if (oriented.Count < 3)
        {
            return Failure("меньше трёх ненулевых стеновых участков");
        }

        List<OrientedSegment> chain = OrderByNearestEndpoint(oriented);
        CornerParams corners = ConjugateChain(chain, maxExtension, minTurnSin);
        EdgeBuildResult built = BuildEdges(chain, corners, naturalGap, tolerance);

        if (built.Edges.Count == 0)
        {
            return Failure("после сопряжения не построено ни одной валидной стороны", built.Hangs, built.Stats);
        }

        bool closedRing = corners.CloseRing
            && built.Hangs.Count == 0
            && built.Edges.Count == chain.Count;

        if (closedRing)
        {
            return new WallContourBuildResult(built.Edges, built.Stats, FailureReason: null, []);
        }

        string reason = built.Edges.Count < 3
            ? "замкнутый контур не собран — возвращаются только валидные стороны"
            : "контур не замкнулся — возвращаются только валидные стороны";
        return new WallContourBuildResult(built.Edges, built.Stats, reason, built.Hangs);
    }

    private static List<OrientedSegment> OrientSegments(IReadOnlyList<WallContourSourceSegment> segments, double tolerance)
    {
        var oriented = new List<OrientedSegment>(segments.Count);

        foreach (WallContourSourceSegment source in segments)
        {
            TopologyPoint delta = source.End - source.Start;
            double length = delta.Length;

            if (length <= tolerance)
            {
                continue;
            }

            oriented.Add(new OrientedSegment(source, source.Start, source.End, delta / length, length));
        }

        return oriented;
    }

    /// <summary>Жадная цепочка: каждый следующий — ближайший свободный торец; при необходимости разворот.</summary>
    private static List<OrientedSegment> OrderByNearestEndpoint(IReadOnlyList<OrientedSegment> segments)
    {
        var unused = new List<OrientedSegment>(segments);
        var chain = new List<OrientedSegment>(segments.Count);

        OrientedSegment current = unused[0];
        unused.RemoveAt(0);
        chain.Add(current);

        while (unused.Count > 0)
        {
            TopologyPoint tip = current.End;
            int bestIndex = -1;
            bool reverse = false;
            double minDistance = double.MaxValue;

            for (int index = 0; index < unused.Count; index++)
            {
                OrientedSegment candidate = unused[index];
                double toStart = tip.DistanceTo(candidate.Start);
                double toEnd = tip.DistanceTo(candidate.End);

                if (toStart < minDistance)
                {
                    minDistance = toStart;
                    bestIndex = index;
                    reverse = false;
                }

                if (toEnd < minDistance)
                {
                    minDistance = toEnd;
                    bestIndex = index;
                    reverse = true;
                }
            }

            OrientedSegment next = unused[bestIndex];
            unused.RemoveAt(bestIndex);
            current = reverse ? next.Reversed() : next;
            chain.Add(current);
        }

        return chain;
    }

    /// <summary>Сопрягает соседние по цепи оси: угол = пересечение при достаточном повороте.</summary>
    private static CornerParams ConjugateChain(IReadOnlyList<OrientedSegment> chain, double maxExtension, double minTurnSin)
    {
        int count = chain.Count;
        var startParam = new double?[count];
        var endParam = new double?[count];

        // last→first только если торцы уже близки — иначе ложный угол через всё здание.
        bool closeRing = chain[^1].End.DistanceTo(chain[0].Start) <= maxExtension;
        int pairCount = closeRing ? count : count - 1;

        for (int index = 0; index < pairCount; index++)
        {
            int nextIndex = (index + 1) % count;
            TrySetCorner(chain[index], chain[nextIndex], index, nextIndex, maxExtension, minTurnSin, startParam, endParam);
        }

        return new CornerParams(startParam, endParam, closeRing);
    }

    private static void TrySetCorner(
        OrientedSegment current,
        OrientedSegment next,
        int currentIndex,
        int nextIndex,
        double maxExtension,
        double minTurnSin,
        double?[] startParam,
        double?[] endParam)
    {
        if (Math.Abs(current.Direction.Cross(next.Direction)) < minTurnSin)
        {
            return;
        }

        TopologyPoint? hit = PlanarMath.LineIntersection(
            current.Start,
            current.Vector,
            next.Start,
            next.Vector,
            ParallelEpsilon);

        if (hit is null)
        {
            return;
        }

        double onCurrent = (hit.Value - current.Start).Dot(current.Direction);
        double onNext = (hit.Value - next.Start).Dot(next.Direction);

        if (!IsWithinSegmentBand(onCurrent, current.Length, maxExtension)
            || !IsWithinSegmentBand(onNext, next.Length, maxExtension))
        {
            return;
        }

        // Угол у End(current) и Start(next) в цепи.
        endParam[currentIndex] = onCurrent;
        startParam[nextIndex] = onNext;
    }

    private static bool IsWithinSegmentBand(double parameter, double length, double maxExtension) =>
        parameter >= -maxExtension && parameter <= length + maxExtension;

    private static EdgeBuildResult BuildEdges(
        IReadOnlyList<OrientedSegment> chain,
        CornerParams corners,
        double naturalGap,
        double tolerance)
    {
        var edges = new List<WallContourEdge>(chain.Count);
        var hangs = new List<WallContourHangInfo>();
        int natural = 0;
        int extension = 0;
        double maxExtensionLength = 0;

        for (int index = 0; index < chain.Count; index++)
        {
            OrientedSegment segment = chain[index];
            double? start = corners.StartParam[index];
            double? end = corners.EndParam[index];

            if (start is null)
            {
                hangs.Add(Hang(segment, isStart: true, chain, index));
            }

            if (end is null)
            {
                hangs.Add(Hang(segment, isStart: false, chain, index));
            }

            if (start is null || end is null || end.Value - start.Value <= tolerance)
            {
                continue;
            }

            TopologyPoint edgeStart = segment.Start + (segment.Direction * start.Value);
            TopologyPoint edgeEnd = segment.Start + (segment.Direction * end.Value);
            edges.Add(new WallContourEdge(
                edgeStart,
                edgeEnd,
                WallContourEdgeKind.Wall,
                segment.Source.SourceId,
                segment.Source.WallDirection));

            Accumulate(Math.Abs(start.Value), naturalGap, ref natural, ref extension, ref maxExtensionLength);
            Accumulate(Math.Abs(end.Value - segment.Length), naturalGap, ref natural, ref extension, ref maxExtensionLength);
        }

        return new EdgeBuildResult(edges, hangs, new WallContourStats(natural, extension, maxExtensionLength));
    }

    private static WallContourHangInfo Hang(
        OrientedSegment segment,
        bool isStart,
        IReadOnlyList<OrientedSegment> chain,
        int index)
    {
        TopologyPoint tip = isStart ? segment.Start : segment.End;
        return new WallContourHangInfo(segment.Source.SourceId, tip, isStart, AdjacentLineDistance(tip, chain, index));
    }

    private static double AdjacentLineDistance(TopologyPoint point, IReadOnlyList<OrientedSegment> chain, int selfIndex)
    {
        int count = chain.Count;
        OrientedSegment prev = chain[(selfIndex - 1 + count) % count];
        OrientedSegment next = chain[(selfIndex + 1) % count];
        return Math.Min(
            PlanarMath.DistanceToLine(point, prev.Start, prev.Direction),
            PlanarMath.DistanceToLine(point, next.Start, next.Direction));
    }

    private static void Accumulate(
        double extensionLength,
        double naturalGap,
        ref int natural,
        ref int extensionCount,
        ref double maxLength)
    {
        if (extensionLength <= naturalGap)
        {
            natural++;
        }
        else
        {
            extensionCount++;
        }

        maxLength = Math.Max(maxLength, extensionLength);
    }

    private static WallContourBuildResult Failure(
        string reason,
        IReadOnlyList<WallContourHangInfo>? hangs = null,
        WallContourStats? stats = null) =>
        new([], stats ?? new WallContourStats(0, 0, 0), reason, hangs ?? []);

    private sealed record CornerParams(double?[] StartParam, double?[] EndParam, bool CloseRing);

    private sealed record EdgeBuildResult(
        List<WallContourEdge> Edges,
        List<WallContourHangInfo> Hangs,
        WallContourStats Stats);

    private sealed record OrientedSegment(
        WallContourSourceSegment Source,
        TopologyPoint Start,
        TopologyPoint End,
        TopologyPoint Direction,
        double Length)
    {
        public TopologyPoint Vector => End - Start;

        public OrientedSegment Reversed() => new(Source, End, Start, Direction.Negate(), Length);
    }
}
