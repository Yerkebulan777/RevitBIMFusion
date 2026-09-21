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

    // Стадия 07: shared-дубли (6.2) + вложенные встречные (6.3), затем отсев по длине/весу.
    public static List<RoomLine> Apply(IReadOnlyList<RoomLine> holeResolvedLines)
    {
        LineFacts[] facts = Snapshot(holeResolvedLines);
        MarkWallMains(facts);
        Dictionary<ElementId, List<int>> byBoundaryElement = BuildBoundaryElementIndex(facts);

        var final = new List<RoomLine>(facts.Length);
        double nestedPadFt = UnitManager.MmToFoot(DimensionThresholds.NestedSameElementsMaxGapMm);
        PlanXyIndex nestedIndex = BuildNestedIndex(facts, nestedPadFt);

        for (int lineIndex = 0; lineIndex < facts.Length; lineIndex++)
        {
            LineFacts line = facts[lineIndex];
            if (line.LengthMm <= DimensionThresholds.SharedBoundaryKeepLengthMm
                && HasLosingOppositeSide(byBoundaryElement, facts, lineIndex))
            {
                continue;
            }

            bool covered = false;
            _ = nestedIndex.Visit(Envelope(line.Line, nestedPadFt), coverIndex =>
            {
                if (coverIndex == lineIndex)
                {
                    return true;
                }

                if (LosesToNestedCover(line, facts[coverIndex]))
                {
                    covered = true;
                    return false;
                }

                return true;
            });

            if (covered || line.LengthMm < line.Line.Weight.MinLengthMmForWeight())
            {
                continue;
            }

            final.Add(line.Line);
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

    // Одна стена малой комнаты: та же комната, inward, Δperp < 3000 мм. Главная — строго самая длинная.
    private static void MarkWallMains(LineFacts[] facts)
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
                if (other == index || facts[other].Side == SideKind.Large || !SameRoomWall(line, facts[other]))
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

    private static bool SameRoomWall(LineFacts left, LineFacts right)
    {
        if (left.RoomId != right.RoomId
            || !VectorHelper.IsParallel(left.Line.Direction, right.Line.Direction)
            || !VectorHelper.AreCoDirectional(left.Line.Perpendicular, right.Line.Perpendicular))
        {
            return false;
        }

        double perpGapMm = UnitManager.FootToWholeMm(Math.Abs(left.Line.PerpOffset - right.Line.PerpOffset));
        return perpGapMm < DimensionThresholds.NestedSameElementsMaxGapMm;
    }

    // Встречные, совпадающая длина. Extra уезжает в Large; дубль Main на Large снимается.
    private static bool HasLosingOppositeSide(
        Dictionary<ElementId, List<int>> byBoundaryElement,
        LineFacts[] facts,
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
                if (siblingIndex == lineIndex)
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
                if (Math.Abs(siblingLengthFt - length) > _sharedLengthTolerance)
                {
                    continue;
                }

                if (LosesBySmallRoomCapacity(line.Side, sibling.Side))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Та же сторона: subset Id — короткая уступает; иначе Rooms.Count / площадь / длина / offset.
    // Встречные: Extra → Large, дубль Main на Large снимается. Длинная покрывающая не удаляется целиком.
    private static bool LosesToNestedCover(LineFacts line, LineFacts cover)
    {
        RoomLine lineGeom = line.Line;
        RoomLine coverGeom = cover.Line;
        if (!VectorHelper.IsParallel(lineGeom.Direction, coverGeom.Direction))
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

        double facing = coverGeom.Perpendicular.DotProduct(lineGeom.Perpendicular);
        bool isSubsetCover = lineInsideCover
            && perpGapMm < DimensionThresholds.NestedSameElementsMaxGapMm
            && line.ElementIds.IsSubsetOf(cover.ElementIds);
        bool isSupersetCover = coverInsideLine
            && perpGapMm < DimensionThresholds.NestedSameElementsMaxGapMm
            && cover.ElementIds.IsSubsetOf(line.ElementIds);
        bool isOppositeCover = facing < 0
            && perpGapMm <= DimensionThresholds.NestedOppositeMaxGapMm;
        if (!isSubsetCover && !isOppositeCover)
        {
            return false;
        }

        bool sameSide = facing >= 0;
        if (sameSide && isSubsetCover && cover.LengthMm > line.LengthMm)
        {
            return true;
        }

        if (isSupersetCover && line.LengthMm > cover.LengthMm)
        {
            return false;
        }

        if (!sameSide)
        {
            return LosesBySmallRoomCapacity(line.Side, cover.Side);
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

    private static bool LosesBySmallRoomCapacity(SideKind line, SideKind other)
        => (line == SideKind.Extra && other == SideKind.Large)
            || (line == SideKind.Large && other == SideKind.Main);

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
            Side = UnitManager.FootSqToMeterSq(dominant.Room.IsoperimetricAreaFtSq) < DimensionThresholds.SmallRoomAreaM2
                ? SideKind.Main
                : SideKind.Large;
            ElementIds = CollectBoundaryElementIds(line);
        }

        public RoomLine Line { get; }
        public double LengthMm { get; }
        public int RoomCount { get; }
        public double AreaSum { get; }
        public ElementId RoomId { get; }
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
