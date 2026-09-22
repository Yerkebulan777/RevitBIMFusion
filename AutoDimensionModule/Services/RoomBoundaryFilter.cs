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
    // 5.2 Shared → 5.3 Nested (склейка той же стороны) → 5.4 Extra малой комнаты → 5.5 длина/вес.
    public static List<DimLine> Apply(
        IReadOnlyList<DimLine> holeResolvedLines,
        IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        LineFacts[] facts = Snapshot(holeResolvedLines);
        var drop = new bool[facts.Length];
        Dictionary<ElementId, List<int>> byBoundaryElement = BuildBoundaryElementIndex(facts);
        double nestedPadFt = UnitManager.MmToFoot(DimensionThresholds.NestedSameElementsMaxGapMm);
        PlanXyIndex nestedIndex = BuildNestedIndex(facts, nestedPadFt);

        DropSharedLargeDuplicates(facts, drop, byBoundaryElement);
        MergeNestedSameSide(facts, drop, nestedIndex, nestedPadFt, walls);
        byBoundaryElement = BuildBoundaryElementIndex(facts);
        nestedIndex = BuildNestedIndex(facts, nestedPadFt);
        DropSmallRoomExtras(facts, drop, byBoundaryElement, nestedIndex, nestedPadFt);
        DropShortByWeight(facts, drop);

        var final = new List<DimLine>(facts.Length);
        for (int index = 0; index < facts.Length; index++)
        {
            if (!drop[index])
            {
                final.Add(facts[index].Line);
            }
        }

        return final;
    }

    private static LineFacts[] Snapshot(IReadOnlyList<DimLine> lines)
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

    private static XyBox Envelope(DimLine line, double padFt)
    {
        var span = new RoomLineCornerJoin.AxisSpan(
            line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset);
        return RoomLineCornerJoin.PaddedEnvelope(span, padFt);
    }

    // 5.2 Shared: встречные, та же стена, та же длина. Только большие помещения.
    // Малые не трогаем — их ряд выбирает 5.4. Победитель: больше iso, затем длиннее, затем WallGapMm.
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

                if (LosesByLargerIsoperimetricAreaThenLength(
                    sibling.AreaSum,
                    sibling.LengthMm,
                    line.AreaSum,
                    line.LengthMm))
                {
                    continue;
                }

                if (line.Line.WallGapMm < sibling.Line.WallGapMm)
                {
                    return true;
                }
            }
        }

        return false;
    }

    // 5.3 Nested: та же сторона, одна линия вдоль внутри другой. Склейка в одну:
    // объединение сегментов (Id и комнаты), отступ — максимальный, WallGapMm заново.
    private static void MergeNestedSameSide(
        LineFacts[] facts,
        bool[] drop,
        PlanXyIndex nestedIndex,
        double nestedPadFt,
        IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        int count = facts.Length;
        var parent = new int[count];
        for (int index = 0; index < count; index++)
        {
            parent[index] = index;
        }

        for (int lineIndex = 0; lineIndex < count; lineIndex++)
        {
            if (drop[lineIndex])
            {
                continue;
            }

            _ = nestedIndex.Visit(Envelope(facts[lineIndex].Line, nestedPadFt), other =>
            {
                if (other != lineIndex && !drop[other] && CanMergeNested(facts[lineIndex], facts[other]))
                {
                    Union(parent, lineIndex, other);
                }

                return true;
            });
        }

        var groups = new Dictionary<int, List<int>>();
        for (int index = 0; index < count; index++)
        {
            if (drop[index])
            {
                continue;
            }

            int root = Find(parent, index);
            if (!groups.TryGetValue(root, out List<int>? group))
            {
                group = [];
                groups[root] = group;
            }

            group.Add(index);
        }

        foreach (List<int> group in groups.Values)
        {
            if (group.Count < 2)
            {
                continue;
            }

            int keeper = group[0];
            var lines = new List<DimLine>(group.Count);
            foreach (int index in group)
            {
                lines.Add(facts[index].Line);
                if (facts[index].LengthMm > facts[keeper].LengthMm)
                {
                    keeper = index;
                }
            }

            facts[keeper] = new LineFacts(MergeNestedGroup(lines, walls));
            foreach (int index in group)
            {
                if (index != keeper)
                {
                    drop[index] = true;
                }
            }
        }
    }

    private static bool CanMergeNested(LineFacts left, LineFacts right)
    {
        DimLine leftGeom = left.Line;
        DimLine rightGeom = right.Line;
        if (!VectorHelper.IsParallel(leftGeom.Direction, rightGeom.Direction)
            || rightGeom.Perpendicular.DotProduct(leftGeom.Perpendicular) < 0)
        {
            return false;
        }

        (double alongMin, double alongMax, double perpOffset) = SegmentMergePredicate.ProjectInto(
            leftGeom.Direction,
            leftGeom.Perpendicular,
            rightGeom.Direction,
            rightGeom.Perpendicular,
            rightGeom.AlongMin,
            rightGeom.AlongMax,
            rightGeom.PerpOffset);

        double perpGapMm = UnitManager.FootToWholeMm(Math.Abs(perpOffset - leftGeom.PerpOffset));
        if (perpGapMm >= DimensionThresholds.NestedSameElementsMaxGapMm)
        {
            return false;
        }

        bool rightInsideLeft = UnitManager.FootToWholeMm(leftGeom.AlongMin - alongMin) <= 0
            && UnitManager.FootToWholeMm(alongMax - leftGeom.AlongMax) <= 0;
        bool leftInsideRight = UnitManager.FootToWholeMm(alongMin - leftGeom.AlongMin) <= 0
            && UnitManager.FootToWholeMm(leftGeom.AlongMax - alongMax) <= 0;
        if (rightInsideLeft && right.ElementIds.IsSubsetOf(left.ElementIds))
        {
            return true;
        }

        return leftInsideRight && left.ElementIds.IsSubsetOf(right.ElementIds);
    }

    private static DimLine MergeNestedGroup(IReadOnlyList<DimLine> lines, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        DimLine frame = lines[0];
        for (int index = 1; index < lines.Count; index++)
        {
            double length = lines[index].AlongMax - lines[index].AlongMin;
            if (length > frame.AlongMax - frame.AlongMin)
            {
                frame = lines[index];
            }
        }

        double alongMin = frame.AlongMin;
        double alongMax = frame.AlongMax;
        double perpOffset = frame.PerpOffset;
        var segments = new List<RoomBoundarySegment>(frame.Segments.Count);
        var elementIds = new SortedSet<long>();

        foreach (DimLine item in lines)
        {
            (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = SegmentMergePredicate.ProjectInto(
                frame.Direction,
                frame.Perpendicular,
                item.Direction,
                item.Perpendicular,
                item.AlongMin,
                item.AlongMax,
                item.PerpOffset);
            alongMin = Math.Min(alongMin, itemAlongMin);
            alongMax = Math.Max(alongMax, itemAlongMax);
            perpOffset = Math.Max(perpOffset, itemPerpOffset);
            segments.AddRange(item.Segments);
            foreach (long elementId in item.DimensionElementIds)
            {
                _ = elementIds.Add(elementId);
            }
        }

        var span = new RoomLineCornerJoin.AxisSpan(
            frame.Direction, frame.Perpendicular, alongMin, alongMax, perpOffset);
        return new DimLine(frame.Direction, frame.Perpendicular, alongMin, alongMax, perpOffset, segments)
        {
            OutwardNormal = frame.OutwardNormal,
            DimensionElementIds = elementIds.Count == 0 ? [] : [.. elementIds],
            WallGapMm = RoomHoleGridReach.AxisGapMm(span, walls),
        };
    }

    private static int Find(int[] parent, int index)
    {
        while (parent[index] != index)
        {
            parent[index] = parent[parent[index]];
            index = parent[index];
        }

        return index;
    }

    private static void Union(int[] parent, int left, int right)
    {
        int leftRoot = Find(parent, left);
        int rightRoot = Find(parent, right);
        if (leftRoot != rightRoot)
        {
            parent[rightRoot] = leftRoot;
        }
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

    // Extra внутри встречной линии: два inward-offset + стена.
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
            DimLine lineGeom = line.Line;
            DimLine coverGeom = cover.Line;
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

            if (other.LengthMm != line.LengthMm)
            {
                return other.LengthMm > line.LengthMm;
            }

            return line.Line.WallGapMm < other.Line.WallGapMm;
        }

        return line.Side == SideKind.Large && other.Side == SideKind.Main && sameLength;
    }

    // 5.5 Длина/вес. Insulation не снимаем (порог 0). Invisible всегда (MinLength = ∞).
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
        public LineFacts(DimLine line)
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

        public DimLine Line { get; }
        public double LengthMm { get; }
        public int RoomCount { get; }
        public double AreaSum { get; }
        public ElementId RoomId { get; }
        public double IsoFt { get; }
        public SideKind Side { get; set; }
        public HashSet<ElementId> ElementIds { get; }
    }

    private static HashSet<ElementId> CollectBoundaryElementIds(DimLine line)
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
