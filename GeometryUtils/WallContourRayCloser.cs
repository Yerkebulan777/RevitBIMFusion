namespace GeometryUtils;

/// <summary>
/// Сопрягает периметральные стеновые участки: упорядочивает по ближайшему торцу (как VectorStitcher),
/// затем строит углы пересечением осей соседних непараллельных сегментов (поворот ≥ порога).
/// </summary>
public static class WallContourRayCloser
{
    private const double ParallelEpsilon = 1e-9;

    /// <summary>
    /// Построить стороны контура: цепочка ближайших торцов → пересечение осей при достаточном повороте.
    /// Возвращает только участки с обоими углами (в порядке цепи); висящие не включаются.
    /// </summary>
    /// <param name="segments">Стеновые участки (предварительно слитые коллинеарные).</param>
    /// <param name="maxExtension">Макс. удлинение/обрезка сегмента до точки пересечения.</param>
    /// <param name="naturalGap">Продление ≤ порога классифицируется как natural.</param>
    /// <param name="tolerance">Допуск нулевой длины сегмента.</param>
    /// <param name="minTurnCross">Мин. |sin| угла поворота между соседями (|dir₁×dir₂|); ниже — слишком параллельны.</param>
    public static WallContourBuildResult Close(
        IReadOnlyList<WallContourSourceSegment> segments,
        double maxExtension,
        double naturalGap,
        double tolerance,
        double minTurnCross)
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        if (segments.Count < 3)
        {
            return Failure("меньше трёх стеновых участков");
        }

        var oriented = new List<OrientedSegment>(segments.Count);
        for (int index = 0; index < segments.Count; index++)
        {
            WallContourSourceSegment source = segments[index];
            TopologyPoint delta = source.End - source.Start;
            double length = delta.Length;

            if (length <= tolerance)
            {
                continue;
            }

            TopologyPoint direction = delta / length;
            oriented.Add(new OrientedSegment(source, source.Start, source.End, direction, length));
        }

        if (oriented.Count < 3)
        {
            return Failure("меньше трёх ненулевых стеновых участков");
        }

        List<OrientedSegment> ordered = OrderByNearestEndpoint(oriented);
        int count = ordered.Count;
        var leftT = new double?[count];
        var rightT = new double?[count];

        // Замыкаем кольцо только если торцы цепочки уже близки — иначе last→first даёт ложный угол.
        bool closeRing = ordered[^1].End.DistanceTo(ordered[0].Start) <= maxExtension;
        int pairCount = closeRing ? count : count - 1;

        for (int index = 0; index < pairCount; index++)
        {
            int nextIndex = (index + 1) % count;
            TryConjugate(ordered[index], ordered[nextIndex], index, nextIndex, maxExtension, minTurnCross, leftT, rightT);
        }

        var edges = new List<WallContourEdge>(count);
        var hangs = new List<WallContourHangInfo>();
        int natural = 0;
        int extension = 0;
        double maxExtensionLength = 0;

        for (int index = 0; index < count; index++)
        {
            OrientedSegment current = ordered[index];
            double? left = leftT[index];
            double? right = rightT[index];

            if (left is null)
            {
                hangs.Add(new WallContourHangInfo(
                    current.Source.SourceId,
                    current.Start,
                    IsStartEnd: true,
                    AdjacentLineDistance(current.Start, ordered, index)));
            }

            if (right is null)
            {
                hangs.Add(new WallContourHangInfo(
                    current.Source.SourceId,
                    current.End,
                    IsStartEnd: false,
                    AdjacentLineDistance(current.End, ordered, index)));
            }

            if (left is null || right is null)
            {
                continue;
            }

            double leftParam = left.Value;
            double rightParam = right.Value;

            if (rightParam - leftParam <= tolerance)
            {
                continue;
            }

            TopologyPoint start = current.Start + (current.Direction * leftParam);
            TopologyPoint end = current.Start + (current.Direction * rightParam);
            edges.Add(new WallContourEdge(start, end, WallContourEdgeKind.Wall, current.Source.SourceId, current.Source.WallDirection));

            Accumulate(Math.Abs(leftParam), naturalGap, ref natural, ref extension, ref maxExtensionLength);
            Accumulate(Math.Abs(rightParam - current.Length), naturalGap, ref natural, ref extension, ref maxExtensionLength);
        }

        var stats = new WallContourStats(natural, extension, maxExtensionLength);

        if (edges.Count == 0)
        {
            return Failure("после сопряжения не построено ни одной валидной стороны", hangs, stats);
        }

        // Цепочка уже упорядочена; полное кольцо — все углы найдены и last↔first сопряжены.
        if (hangs.Count == 0 && closeRing && edges.Count == count)
        {
            return new WallContourBuildResult(edges, stats, null, []);
        }

        string reason = edges.Count < 3
            ? "замкнутый контур не собран — возвращаются только валидные стороны"
            : "контур не замкнулся — возвращаются только валидные стороны";
        return new WallContourBuildResult(edges, stats, reason, hangs);
    }

    /// <summary>Упорядочить сегменты жадно по ближайшему торцу; при необходимости развернуть.</summary>
    private static List<OrientedSegment> OrderByNearestEndpoint(IReadOnlyList<OrientedSegment> segments)
    {
        var unused = new List<OrientedSegment>(segments);
        var ordered = new List<OrientedSegment>(segments.Count);

        OrientedSegment current = unused[0];
        unused.RemoveAt(0);
        ordered.Add(current);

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

            if (reverse)
            {
                next = next.Reversed();
            }

            ordered.Add(next);
            current = next;
        }

        return ordered;
    }

    /// <summary>
    /// Сопряжение двух соседних по цепи сегментов: пересечение осей при повороте ≥ порога,
    /// точка в пределах ±maxExtension от каждого отрезка.
    /// </summary>
    private static void TryConjugate(
        OrientedSegment current,
        OrientedSegment next,
        int currentIndex,
        int nextIndex,
        double maxExtension,
        double minTurnCross,
        double?[] leftT,
        double?[] rightT)
    {
        if (Math.Abs(current.Direction.Cross(next.Direction)) < minTurnCross)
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

        double currentParam = (hit.Value - current.Start).Dot(current.Direction);
        double nextParam = (hit.Value - next.Start).Dot(next.Direction);

        // Точка может лежать на теле сегмента (обрезка) или за торцом (продление ≤ maxExtension).
        if (currentParam < -maxExtension || currentParam > current.Length + maxExtension)
        {
            return;
        }

        if (nextParam < -maxExtension || nextParam > next.Length + maxExtension)
        {
            return;
        }

        rightT[currentIndex] = currentParam;
        leftT[nextIndex] = nextParam;
    }

    private static double AdjacentLineDistance(TopologyPoint point, IReadOnlyList<OrientedSegment> ordered, int selfIndex)
    {
        int count = ordered.Count;
        OrientedSegment prev = ordered[(selfIndex - 1 + count) % count];
        OrientedSegment next = ordered[(selfIndex + 1) % count];
        return Math.Min(
            PlanarMath.DistanceToLine(point, prev.Start, prev.Direction),
            PlanarMath.DistanceToLine(point, next.Start, next.Direction));
    }

    private static void Accumulate(
        double extension,
        double naturalGap,
        ref int natural,
        ref int extensionCount,
        ref double maxLength)
    {
        if (extension <= naturalGap)
        {
            natural++;
        }
        else
        {
            extensionCount++;
        }

        maxLength = Math.Max(maxLength, extension);
    }

    private static WallContourBuildResult Failure(
        string reason,
        IReadOnlyList<WallContourHangInfo>? hangs = null,
        WallContourStats? stats = null) =>
        new([], stats ?? new WallContourStats(0, 0, 0), reason, hangs ?? []);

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
