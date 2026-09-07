using Autodesk.Revit.DB;

namespace GeometryUtils;

/// <summary>
/// Cleanup шпор: отсев interior spur до сопряжения углов и переклассификация hang→spur после рёбер.
/// </summary>
internal static class WallContourSpurFilter
{
    /// <summary>
    /// Шпора внутрь: T у строгой внутренности чужой оси + второй торец без L-соседа.
    /// Удаляется до conjugacy. Кейс tip у торца хоста (колонна) — в ReclassifyInteriorHangSpurs.
    /// </summary>
    public static (List<OrientedSegment> Kept, List<WallContourDroppedInfo> Dropped) DropInteriorSpurs(
        IReadOnlyList<OrientedSegment> segments,
        double tipTolerance,
        double maxExtension,
        double minTurnSin)
    {
        var kept = new List<OrientedSegment>(segments.Count);
        var dropped = new List<WallContourDroppedInfo>();

        for (int index = 0; index < segments.Count; index++)
        {
            OrientedSegment segment = segments[index];
            InteriorTStub tStub = FindInteriorTStub(segment, segments, index, tipTolerance, minTurnSin);

            if (!tStub.AtStart && !tStub.AtEnd)
            {
                kept.Add(segment);
                continue;
            }

            bool bothT = tStub.AtStart && tStub.AtEnd;
            XYZ freeTip = tStub.AtStart && !tStub.AtEnd
                ? segment.End
                : tStub.AtEnd && !tStub.AtStart
                    ? segment.Start
                    : XYZ.Zero;

            // maxExtension — евклид до торца L; tipTolerance — вдоль оси у matched endpoint (column past host).
            bool freeHasLNeighbor = !bothT
                && IsNearOtherEndpoint(
                    freeTip,
                    segments,
                    index,
                    tolerance: maxExtension,
                    minTurnSin: minTurnSin,
                    alongEndpointTolerance: tipTolerance);

            if (bothT || !freeHasLNeighbor)
            {
                dropped.Add(new WallContourDroppedInfo(segment.Source.SourceId));
                continue;
            }

            kept.Add(segment);
        }

        return (kept, dropped);
    }

    /// <summary>
    /// Hang: tip у чужой оси (полоса сегмента) или Δperp ≤ порог до непараллельной прямой,
    /// и второй торец без L → spur (колонна 5214437: tip «мимо» торца хоста, DistanceToLine ≈ порог).
    /// Фасадный разрыв, где второй торец у соседа, остаётся Hang.
    /// L второго торца: анизотропно (ray / naturalGap), как в DropInteriorSpurs.
    /// </summary>
    public static (List<WallContourHangInfo> Hangs, List<WallContourDroppedInfo> Dropped)
        ReclassifyInteriorHangSpurs(
            IReadOnlyList<WallContourHangInfo> hangs,
            IReadOnlyList<OrientedSegment> segments,
            double tipTolerance,
            double maxExtension,
            double minTurnSin)
    {
        var keptHangs = new List<WallContourHangInfo>();
        var dropped = new List<WallContourDroppedInfo>();
        var droppedIds = new HashSet<long>();

        foreach (WallContourHangInfo hang in hangs)
        {
            OrientedSegment? self = null;
            int selfIndex = -1;

            for (int index = 0; index < segments.Count; index++)
            {
                if (segments[index].Source.SourceId == hang.SourceId)
                {
                    self = segments[index];
                    selfIndex = index;
                    break;
                }
            }

            if (self is null)
            {
                keptHangs.Add(hang);
                continue;
            }

            XYZ otherTip = hang.IsStartEnd ? self.End : self.Start;

            // Как DropInteriorSpurs free tip: евклид ≤ ray, вдоль ≤ tipTolerance.
            if (IsNearOtherEndpoint(
                    otherTip,
                    segments,
                    selfIndex,
                    tolerance: maxExtension,
                    minTurnSin: minTurnSin,
                    alongEndpointTolerance: tipTolerance))
            {
                keptHangs.Add(hang);
                continue;
            }

            bool onHost = false;

            for (int index = 0; index < segments.Count; index++)
            {
                if (index == selfIndex || segments[index].Source.SourceId == hang.SourceId)
                {
                    continue;
                }

                OrientedSegment other = segments[index];

                if (Math.Abs(PlanarMath.CrossZ(self.Direction, other.Direction)) < minTurnSin)
                {
                    continue;
                }

                if (PlanarMath.IsNearSegmentBand(
                        hang.EndPoint,
                        other.Start,
                        other.Direction,
                        other.Length,
                        tipTolerance,
                        tipTolerance))
                {
                    onHost = true;
                    break;
                }
            }

            // Tip «мимо» торца: DistanceToLine ≤ порог, но проекция вне полосы сегмента.
            if (!onHost
                && !double.IsPositiveInfinity(hang.NearestNonParallelDistance)
                && hang.NearestNonParallelDistance <= tipTolerance)
            {
                onHost = true;
            }

            if (!onHost)
            {
                keptHangs.Add(hang);
                continue;
            }

            if (droppedIds.Add(hang.SourceId))
            {
                dropped.Add(new WallContourDroppedInfo(hang.SourceId));
            }
        }

        return (keptHangs, dropped);
    }

    /// <summary>
    /// Какие торцы участка приходят во внутренность чужой непараллельной оси (T-стык).
    /// </summary>
    public static InteriorTStub FindInteriorTStub(
        OrientedSegment segment,
        IReadOnlyList<OrientedSegment> segments,
        int selfIndex,
        double tolerance,
        double minTurnSin)
    {
        bool atStart = false;
        bool atEnd = false;

        for (int index = 0; index < segments.Count; index++)
        {
            if (index == selfIndex)
            {
                continue;
            }

            OrientedSegment other = segments[index];

            if (Math.Abs(PlanarMath.CrossZ(segment.Direction, other.Direction)) < minTurnSin)
            {
                continue;
            }

            bool startHit = PlanarMath.IsNearSegmentInterior(segment.Start, other.Start, other.Direction, other.Length, tolerance);
            bool endHit = PlanarMath.IsNearSegmentInterior(segment.End, other.Start, other.Direction, other.Length, tolerance);

            if (!startHit && !endHit)
            {
                continue;
            }

            atStart |= startHit;
            atEnd |= endHit;
        }

        return new InteriorTStub(atStart, atEnd);
    }

    /// <summary>
    /// Торец лежит у start/end чужой оси в пределах tolerance (L-сосед торец-в-торец).
    /// alongEndpointTolerance &gt; 0: помимо евклидова расстояния ≤ tolerance,
    /// проекция tip на ось other должна быть у matched торца в пределах alongEndpointTolerance
    /// (|param| у Start, |param − length| у End).
    /// Исключает «мимо торца хоста» и ложный L «рядом со Start, но проекция в середине».
    /// </summary>
    private static bool IsNearOtherEndpoint(
        XYZ tip,
        IReadOnlyList<OrientedSegment> segments,
        int selfIndex,
        double tolerance,
        double minTurnSin,
        double alongEndpointTolerance = 0)
    {
        for (int index = 0; index < segments.Count; index++)
        {
            if (index == selfIndex)
            {
                continue;
            }

            OrientedSegment other = segments[index];

            if (Math.Abs(PlanarMath.CrossZ(segments[selfIndex].Direction, other.Direction)) < minTurnSin)
            {
                continue;
            }

            double param = (tip - other.Start).DotProduct(other.Direction);

            if ((tip - other.Start).GetLength() <= tolerance
                && (alongEndpointTolerance <= 0 || Math.Abs(param) <= alongEndpointTolerance))
            {
                return true;
            }

            if ((tip - other.End).GetLength() <= tolerance
                && (alongEndpointTolerance <= 0
                    || Math.Abs(param - other.Length) <= alongEndpointTolerance))
            {
                return true;
            }
        }

        return false;
    }
}
