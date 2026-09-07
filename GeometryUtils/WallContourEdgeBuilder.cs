using Autodesk.Revit.DB;

namespace GeometryUtils;

/// <summary>
/// Построение валидных сторон контура из параметров углов: T-стыки и parallel-stub → Dropped, иначе рёбра/hang.
/// </summary>
internal static class WallContourEdgeBuilder
{
    public static EdgeBuildResult BuildEdges(
        IReadOnlyList<OrientedSegment> segments,
        CornerParams corners,
        double naturalGap,
        double tolerance,
        double minTurnSin,
        double maxParallelStubSin,
        double maxParallelStubPerp)
    {
        var edges = new List<WallContourEdge>(segments.Count);
        var hangs = new List<WallContourHangInfo>();
        var dropped = new List<WallContourDroppedInfo>();

        for (int index = 0; index < segments.Count; index++)
        {
            OrientedSegment segment = segments[index];

            if (IsRedundantParallelStub(segment, segments, index, tolerance, maxParallelStubSin, maxParallelStubPerp))
            {
                dropped.Add(new WallContourDroppedInfo(segment.Source.SourceId));
                continue;
            }

            double? start = corners.StartParam[index];
            double? end = corners.EndParam[index];

            InteriorTStub tStub = WallContourSpurFilter.FindInteriorTStub(
                segment,
                segments,
                index,
                naturalGap,
                minTurnSin);

            if (tStub.AtStart || tStub.AtEnd)
            {
                // Угол в T-стыке не строится (ConjugateAllPairs требует торец у обеих осей).
                // Внутренняя перегородка — T с обоих концов либо без угла на втором конце — отбрасывается.
                // Периметральная стена с нормальным углом на другом конце остаётся: T-конец берём по торцу.
                bool startResolvable = tStub.AtStart || start is not null;
                bool endResolvable = tStub.AtEnd || end is not null;

                if ((tStub.AtStart && tStub.AtEnd) || !startResolvable || !endResolvable)
                {
                    dropped.Add(new WallContourDroppedInfo(segment.Source.SourceId));
                    continue;
                }

                start ??= 0;
                end ??= segment.Length;
            }

            if (start is null)
            {
                hangs.Add(Hang(segment, isStart: true, segments, index, minTurnSin));
            }

            if (end is null)
            {
                hangs.Add(Hang(segment, isStart: false, segments, index, minTurnSin));
            }

            if (start is null || end is null || end.Value - start.Value <= tolerance)
            {
                continue;
            }

            XYZ edgeStart = segment.Start + (segment.Direction * start.Value);
            XYZ edgeEnd = segment.Start + (segment.Direction * end.Value);
            edges.Add(new WallContourEdge(
                edgeStart,
                edgeEnd,
                WallContourEdgeKind.Wall,
                segment.Source.SourceId,
                segment.Source.WallDirection));
        }

        return new EdgeBuildResult(edges, hangs, dropped);
    }

    /// <summary>
    /// Короткая почти параллельная хорда (типично тесселяция дуги) вдоль более длинного участка контура.
    /// </summary>
    private static bool IsRedundantParallelStub(
        OrientedSegment segment,
        IReadOnlyList<OrientedSegment> segments,
        int selfIndex,
        double tolerance,
        double maxParallelStubSin,
        double maxParallelStubPerp)
    {
        for (int index = 0; index < segments.Count; index++)
        {
            if (index == selfIndex)
            {
                continue;
            }

            OrientedSegment other = segments[index];

            if (other.Length <= segment.Length + tolerance)
            {
                continue;
            }

            if (Math.Abs(PlanarMath.CrossZ(segment.Direction, other.Direction)) > maxParallelStubSin)
            {
                continue;
            }

            if (PlanarMath.DistanceToLine(segment.Start, other.Start, other.Direction) > maxParallelStubPerp)
            {
                continue;
            }

            if (PlanarMath.SegmentsHaveAlongOverlap(
                    segment.Start,
                    segment.End,
                    other.Start,
                    other.End,
                    other.Direction,
                    tolerance))
            {
                return true;
            }
        }

        return false;
    }

    private static WallContourHangInfo Hang(
        OrientedSegment segment,
        bool isStart,
        IReadOnlyList<OrientedSegment> segments,
        int index,
        double minTurnSin)
    {
        XYZ tip = isStart ? segment.Start : segment.End;
        (_, double distance) = WallContourCornerConjugator.FindNearestNonParallel(
            tip,
            segment,
            segments,
            index,
            minTurnSin);

        return new WallContourHangInfo(segment.Source.SourceId, tip, isStart, distance);
    }
}
