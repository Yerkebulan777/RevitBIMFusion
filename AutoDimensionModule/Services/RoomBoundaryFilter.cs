using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryFilter
{
    private enum SideKind
    {
        Large,
        Main,
        Extra,
    }

    private static readonly double _sharedLengthTolerance = UnitManager.MmToFoot(DimensionThresholds.SharedBoundaryLengthToleranceMm);

    // Стадия 07 после hole-пар. Каждый проход — один пункт шага 5, без общей победы.
    // 5.2 Shared → 5.3 Nested (та же сторона) → 5.4 Extra малой комнаты → 5.5 длина/вес.
    public static List<RoomLine> Apply(IReadOnlyList<RoomLine> holeResolvedLines)
    {
        LineFacts[] facts = Snapshot(holeResolvedLines);
        var drop = new bool[facts.Length];
        Dictionary<ElementId, List<int>> byBoundaryElement = BuildBoundaryElementIndex(facts);
        double nestedPadFt = UnitManager.MmToFoot(DimensionThresholds.NestedSameElementsMaxGapMm);
        PlanXyIndex nestedIndex = BuildNestedIndex(facts, nestedPadFt);

        DropSharedLargeDuplicates(facts, drop, byBoundaryElement);
        DropNestedSameSide(facts, drop, nestedIndex, nestedPadFt);
        DropSmallRoomExtras(facts, drop, byBoundaryElement, nestedIndex, nestedPadFt);
        DropShortByWeight(facts, drop);

        var final = new List<RoomLine>(facts.Length);
        for (int index = 0; index < facts.Length; index++)
        {
            if (!drop[index])
            {
                final.Add(facts[index].Line);
            }
        }

        return final;
    }

    private static LineFacts[] Snapshot(IReadOnlyList<RoomLine> lines)
    {
        var facts = new LineFacts[lines.Count];
        for (int index = 0; index < lines.Count; index++)
        {
            facts[index] = new LineFacts(lines[index]);
        }

        return facts;
    }

    private static Dictionary<ElementId, List<int>> BuildBoundaryElementIndex(LineFacts[] facts)
    {
        var index = new Dictionary<ElementId, List<int>>();
        for (int lineIndex = 0; lineIndex < facts.Length; lineIndex++)
        {
            foreach (RoomBoundarySegment segment in facts[lineIndex].Line.Segments)
            {
                if (segment.BoundaryElementId == ElementId.InvalidElementId)
                {
                    continue;
                }

                if (!index.TryGetValue(segment.BoundaryElementId, out List<int>? bucket))
                {
                    bucket = [];
                    index[segment.BoundaryElementId] = bucket;
                }

                if (bucket.Count == 0 || bucket[^1] != lineIndex)
                {
                    bucket.Add(lineIndex);
                }
            }
        }

        return index;
    }

    private static PlanXyIndex BuildNestedIndex(LineFacts[] facts, double padFt)
    {
        var index = new PlanXyIndex(padFt);
        for (int i = 0; i < facts.Length; i++)
        {
            index.Add(i, Envelope(facts[i].Line, padFt));
        }

        return index;
    }

    private static XyBox Envelope(RoomLine line, double padFt)
    {
        var span = new RoomLineCornerJoin.AxisSpan(
            line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset);
        return RoomLineCornerJoin.PaddedEnvelope(span, padFt);
    }

    // 5.2 Shared: встречные, та же стена, та же длина. Только большие помещения.
    // Малые не трогаем — их ряд выбирает 5.4. Победитель: больше iso, затем длиннее.
    private static void DropSharedLargeDuplicates(
        LineFacts[] facts,
        bool[] drop,
        Dictionary<ElementId, List<int>> byBoundaryElement)
    {
        for (int lineIndex = 0; lineIndex < facts.Length; lineIndex++)
        {
            LineFacts line = facts[lineIndex];
            if (drop[lineIndex]
                || line.Side != SideKind.Large
                || line.LengthMm > DimensionThresholds.SharedBoundaryKeepLengthMm)
            {
                continue;
            }

            if (HasLosingSharedLarge(byBoundaryElement, facts, drop, lineIndex))
            {
                drop[lineIndex] = true;
            }
        }
    }

    private static bool HasLosingSharedLarge(
        Dictionary<ElementId, List<int>> byBoundaryElement,
        LineFacts[] facts,
        bool[] drop,
        int lineIndex)
    {
        LineFacts line = facts[lineIndex];
        double length = line.Line.AlongMax - line.Line.AlongMin;

        foreach (RoomBoundarySegment segment in line.Line.Segments)
        {
            if (!byBoundaryElement.TryGetValue(segment.BoundaryElementId, out List<int>? siblings))
            {
                continue;
            }

            foreach (int siblingIndex in siblings)
            {
                if (siblingIndex == lineIndex || drop[siblingIndex])
                {
                    continue;
                }

                LineFacts sibling = facts[siblingIndex];
                if (sibling.Side != SideKind.Large
                    || sibling.Line.Perpendicular.DotProduct(line.Line.Perpendicular) >= 0
                    || sibling.RoomId == line.RoomId)
                {
                    continue;
                }

                double siblingLengthFt = sibling.Line.AlongMax - sibling.Line.AlongMin;
                if (Math.Abs(siblingLengthFt - length) > _sharedLengthTolerance)
                {
                    continue;
                }

                if (LosesByLargerIsoperimetricAreaThenLength(
                    line.AreaSum,
                    line.LengthMm,
                    sibling.AreaSum,
                    sibling.LengthMm))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // 5.3 Nested: только та же сторона. Короткая с subset Id уступает длинной;
    // иначе Rooms.Count / iso / длина / offset. Встречные сюда не входят.
    private static void DropNestedSameSide(
        LineFacts[] facts,
        bool[] drop,
        PlanXyIndex nestedIndex,
        double nestedPadFt)
    {
        for (int lineIndex = 0; lineIndex < facts.Length; lineIndex++)
        {
            if (drop[lineIndex])
            {
                continue;
            }

            LineFacts line = facts[lineIndex];
            bool covered = false;
            _ = nestedIndex.Visit(Envelope(line.Line, nestedPadFt), coverIndex =>
            {
                if (coverIndex == lineIndex || drop[coverIndex])
                {
                    return true;
                }

                if (LosesToSameSideNestedCover(line, facts[coverIndex]))
                {
                    covered = true;
                    return false;
                }

                return true;
            });

            if (covered)
            {
                drop[lineIndex] = true;
            }
        }
    }

    private static bool LosesToSameSideNestedCover(LineFacts line, LineFacts cover)
    {
        RoomLine lineGeom = line.Line;
        RoomLine coverGeom = cover.Line;
        if (!VectorHelper.IsParallel(lineGeom.Direction, coverGeom.Direction)
            || coverGeom.Perpendicular.DotProduct(lineGeom.Perpendicular) < 0)
        {
            return false;
        }

        (double alongMin, double alongMax, double perpOffset) = SegmentMergePredicate.ProjectInto(
            coverGeom.Direction,
            coverGeom.Perpendicular,
            lineGeom.Direction,
            lineGeom.Perpendicular,
            lineGeom.AlongMin,
            lineGeom.AlongMax,
            lineGeom.PerpOffset);

        double perpGapMm = UnitManager.FootToWholeMm(Math.Abs(perpOffset - coverGeom.PerpOffset));
        bool lineInsideCover = UnitManager.FootToWholeMm(coverGeom.AlongMin - alongMin) <= 0
            && UnitManager.FootToWholeMm(alongMax - coverGeom.AlongMax) <= 0;
        bool coverInsideLine = UnitManager.FootToWholeMm(alongMin - coverGeom.AlongMin) <= 0
            && UnitManager.FootToWholeMm(coverGeom.AlongMax - alongMax) <= 0;
        if (!lineInsideCover && !coverInsideLine)
        {
            return false;
        }

        bool isSubsetCover = lineInsideCover
            && perpGapMm < DimensionThresholds.NestedSameElementsMaxGapMm
            && line.ElementIds.IsSubsetOf(cover.ElementIds);
        bool isSupersetCover = coverInsideLine
            && perpGapMm < DimensionThresholds.NestedSameElementsMaxGapMm
            && cover.ElementIds.IsSubsetOf(line.ElementIds);
        if (!isSubsetCover)
        {
            return false;
        }

        if (cover.LengthMm > line.LengthMm)
        {
            return true;
        }

        if (isSupersetCover && line.LengthMm > cover.LengthMm)
        {
            return false;
        }

        if (cover.RoomCount != line.RoomCount)
        {
            return cover.RoomCount > line.RoomCount;
        }

        if (LosesByLargerIsoperimetricAreaThenLength(
            line.AreaSum,
            line.LengthMm,
            cover.AreaSum,
            cover.LengthMm))
        {
            return true;
        }

        if (LosesByLargerIsoperimetricAreaThenLength(
            cover.AreaSum,
            cover.LengthMm,
            line.AreaSum,
            line.LengthMm))
        {
            return false;
        }

        return RoomOffsetLineBuilder.OffsetMm(lineGeom) > RoomOffsetLineBuilder.OffsetMm(coverGeom);
    }

    // 5.4 Extra малой комнаты: габарит (самая длинная линия комнаты) внутри;
    // проёмы уходят на встречную сторону. Shared/Nested сюда не входят.
    private static void DropSmallRoomExtras(
        LineFacts[] facts,
        bool[] drop,
        Dictionary<ElementId, List<int>> byBoundaryElement,
        PlanXyIndex nestedIndex,
        double nestedPadFt)
    {
        MarkRoomMains(facts);
        for (int lineIndex = 0; lineIndex < facts.Length; lineIndex++)
        {
            if (drop[lineIndex])
            {
                continue;
            }

            if (HasLosingSmallRoomOpposite(byBoundaryElement, facts, drop, lineIndex)
                || IsExtraInsideOpposite(facts, drop, nestedIndex, nestedPadFt, lineIndex))
            {
                drop[lineIndex] = true;
            }
        }
    }

    private static void MarkRoomMains(LineFacts[] facts)
    {
        for (int index = 0; index < facts.Length; index++)
        {
            LineFacts line = facts[index];
            if (line.Side == SideKind.Large)
            {
                continue;
            }

            bool hasLonger = false;
            for (int other = 0; other < facts.Length; other++)
            {
                if (other == index || facts[other].Side == SideKind.Large || facts[other].RoomId != line.RoomId)
                {
                    continue;
                }

                if (facts[other].LengthMm > line.LengthMm)
                {
                    hasLonger = true;
                    break;
                }
            }

            line.Side = hasLonger ? SideKind.Extra : SideKind.Main;
        }
    }

    private static bool HasLosingSmallRoomOpposite(
        Dictionary<ElementId, List<int>> byBoundaryElement,
        LineFacts[] facts,
        bool[] drop,
        int lineIndex)
    {
        LineFacts line = facts[lineIndex];
        double length = line.Line.AlongMax - line.Line.AlongMin;

        foreach (RoomBoundarySegment segment in line.Line.Segments)
        {
            if (!byBoundaryElement.TryGetValue(segment.BoundaryElementId, out List<int>? siblings))
            {
                continue;
            }

            foreach (int siblingIndex in siblings)
            {
                if (siblingIndex == lineIndex || drop[siblingIndex])
                {
                    continue;
                }

                LineFacts sibling = facts[siblingIndex];
                if (sibling.Line.Perpendicular.DotProduct(line.Line.Perpendicular) >= 0
                    || sibling.RoomId == line.RoomId)
                {
                    continue;
                }

                double siblingLengthFt = sibling.Line.AlongMax - sibling.Line.AlongMin;
                bool sameLength = Math.Abs(siblingLengthFt - length) <= _sharedLengthTolerance;
                if (line.Side != SideKind.Extra && !sameLength)
                {
                    continue;
                }

                if (LosesBySmallRoomCapacity(line, sibling, sameLength))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Extra внутри встречной линии: два inward-offset + стена часто > NestedOppositeMaxGapMm.
    private static bool IsExtraInsideOpposite(
        LineFacts[] facts,
        bool[] drop,
        PlanXyIndex nestedIndex,
        double nestedPadFt,
        int lineIndex)
    {
        LineFacts line = facts[lineIndex];
        if (line.Side != SideKind.Extra)
        {
            return false;
        }

        bool inside = false;
        _ = nestedIndex.Visit(Envelope(line.Line, nestedPadFt), coverIndex =>
        {
            if (coverIndex == lineIndex || drop[coverIndex])
            {
                return true;
            }

            LineFacts cover = facts[coverIndex];
            RoomLine lineGeom = line.Line;
            RoomLine coverGeom = cover.Line;
            if (!VectorHelper.IsParallel(lineGeom.Direction, coverGeom.Direction)
                || coverGeom.Perpendicular.DotProduct(lineGeom.Perpendicular) >= 0)
            {
                return true;
            }

            (double alongMin, double alongMax, double perpOffset) = SegmentMergePredicate.ProjectInto(
                coverGeom.Direction,
                coverGeom.Perpendicular,
                lineGeom.Direction,
                lineGeom.Perpendicular,
                lineGeom.AlongMin,
                lineGeom.AlongMax,
                lineGeom.PerpOffset);

            double perpGapMm = UnitManager.FootToWholeMm(Math.Abs(perpOffset - coverGeom.PerpOffset));
            bool lineInsideCover = UnitManager.FootToWholeMm(coverGeom.AlongMin - alongMin) <= 0
                && UnitManager.FootToWholeMm(alongMax - coverGeom.AlongMax) <= 0;
            if (lineInsideCover && perpGapMm < DimensionThresholds.NestedSameElementsMaxGapMm)
            {
                inside = true;
                return false;
            }

            return true;
        });

        return inside;
    }

    private static bool LosesBySmallRoomCapacity(LineFacts line, LineFacts other, bool sameLength)
    {
        if (line.Side == SideKind.Extra)
        {
            if (other.Side != SideKind.Extra)
            {
                return true;
            }

            double isoDelta = other.IsoFt - line.IsoFt;
            if (Math.Abs(isoDelta) > 1e-9)
            {
                return isoDelta < 0;
            }

            return other.LengthMm > line.LengthMm;
        }

        return line.Side == SideKind.Large && other.Side == SideKind.Main && sameLength;
    }

    // 5.5 Длина/вес. Invisible всегда (MinLength = ∞).
    private static void DropShortByWeight(LineFacts[] facts, bool[] drop)
    {
        for (int index = 0; index < facts.Length; index++)
        {
            if (drop[index])
            {
                continue;
            }

            LineFacts line = facts[index];
            if (line.LengthMm < line.Line.Weight.MinLengthMmForWeight())
            {
                drop[index] = true;
            }
        }
    }

    private static bool LosesByLargerIsoperimetricAreaThenLength(
        double isoperimetricArea,
        double lengthMm,
        double otherIsoperimetricArea,
        double otherLengthMm)
    {
        double isoperimetricDelta = otherIsoperimetricArea - isoperimetricArea;
        if (Math.Abs(isoperimetricDelta) > 1e-9)
        {
            return isoperimetricDelta > 0;
        }

        return otherLengthMm > lengthMm;
    }

    private sealed class LineFacts
    {
        public LineFacts(RoomLine line)
        {
            Line = line;
            LengthMm = UnitManager.FootToWholeMm(line.AlongMax - line.AlongMin);
            IReadOnlyList<RoomRef> rooms = line.Rooms;
            RoomCount = rooms.Count;
            AreaSum = rooms.Sum(static room => room.IsoperimetricAreaFtSq);
            RoomBoundarySegment dominant = line.Dominant;
            RoomId = dominant.Room.Id;
            IsoFt = dominant.Room.IsoperimetricAreaFtSq;
            Side = UnitManager.FootSqToMeterSq(IsoFt) < DimensionThresholds.SmallRoomAreaM2
                ? SideKind.Main
                : SideKind.Large;
            ElementIds = CollectBoundaryElementIds(line);
        }

        public RoomLine Line { get; }
        public double LengthMm { get; }
        public int RoomCount { get; }
        public double AreaSum { get; }
        public ElementId RoomId { get; }
        public double IsoFt { get; }
        public SideKind Side { get; set; }
        public HashSet<ElementId> ElementIds { get; }
    }

    private static HashSet<ElementId> CollectBoundaryElementIds(RoomLine line)
    {
        var ids = new HashSet<ElementId>();
        foreach (RoomBoundarySegment segment in line.Segments)
        {
            if (segment.BoundaryElementId != ElementId.InvalidElementId)
            {
                _ = ids.Add(segment.BoundaryElementId);
            }
        }

        return ids;
    }
}
