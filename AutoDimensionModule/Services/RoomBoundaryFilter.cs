using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryFilter
{
    private static readonly double _sharedLengthTolerance = UnitManager.MmToFoot(DimensionThresholds.SharedBoundaryLengthToleranceMm);

    // Стадия 07: shared-дубли (6.2) + вложенные встречные (6.3), затем отсев по длине/весу.
    public static List<RoomLine> Apply(IReadOnlyList<RoomLine> holeResolvedLines)
    {
        var alongLengthMm = new List<double>(holeResolvedLines.Count);
        var roomCounts = new List<int>(holeResolvedLines.Count);
        var roomAreaSums = new List<double>(holeResolvedLines.Count);
        var boundaryElementIds = new List<HashSet<ElementId>>(holeResolvedLines.Count);
        foreach (RoomLine line in holeResolvedLines)
        {
            double lengthFt = line.AlongMax - line.AlongMin;
            alongLengthMm.Add(UnitManager.FootToWholeMm(lengthFt));
            (int roomCount, double areaSum) = RoomStats(line);
            roomCounts.Add(roomCount);
            roomAreaSums.Add(areaSum);
            boundaryElementIds.Add(CollectBoundaryElementIds(line));
        }

        Dictionary<ElementId, List<RoomLine>> byBoundaryElement = BuildBoundaryElementIndex(holeResolvedLines);

        var final = new List<RoomLine>(holeResolvedLines.Count);
        double nestedPadFt = UnitManager.MmToFoot(DimensionThresholds.NestedSameElementsMaxGapMm);
        PlanXyIndex nestedIndex = BuildNestedIndex(holeResolvedLines, nestedPadFt);

        for (int lineIndex = 0; lineIndex < holeResolvedLines.Count; lineIndex++)
        {
            RoomLine line = holeResolvedLines[lineIndex];
            double lineLengthMm = alongLengthMm[lineIndex];

            if (lineLengthMm <= DimensionThresholds.SharedBoundaryKeepLengthMm
                && UnitManager.FootSqToMeterSq(line.Dominant.Room.AreaFtSq) < DimensionThresholds.SmallRoomAreaM2
                && HasLosingOppositeSide(
                    byBoundaryElement,
                    line,
                    lineLengthMm,
                    roomCounts[lineIndex],
                    roomAreaSums[lineIndex]))
            {
                continue;
            }

            bool covered = false;
            _ = nestedIndex.Visit(Envelope(line, nestedPadFt), coverIndex =>
            {
                if (coverIndex == lineIndex)
                {
                    return true;
                }

                if (LosesToNestedCover(
                    line,
                    holeResolvedLines[coverIndex],
                    lineLengthMm,
                    alongLengthMm[coverIndex],
                    roomCounts[lineIndex],
                    roomCounts[coverIndex],
                    roomAreaSums[lineIndex],
                    roomAreaSums[coverIndex],
                    boundaryElementIds[lineIndex],
                    boundaryElementIds[coverIndex]))
                {
                    covered = true;
                    return false;
                }

                return true;
            });

            if (covered)
            {
                continue;
            }

            if (lineLengthMm < line.Weight.MinLengthMmForWeight())
            {
                continue;
            }

            final.Add(line);
        }

        return final;
    }

    // Индекс по ВСЕМ элементам линии, а не только по доминанте: после merge линия покрывает несколько
    // стен, и пара «та же стена с другой стороны» по одной доминанте не находится (доминанта соседа —
    // почти всегда другой элемент).
    private static Dictionary<ElementId, List<RoomLine>> BuildBoundaryElementIndex(IReadOnlyList<RoomLine> lines)
    {
        var index = new Dictionary<ElementId, List<RoomLine>>();

        foreach (RoomLine line in lines)
        {
            foreach (RoomBoundarySegment segment in line.Segments)
            {
                if (segment.BoundaryElementId == ElementId.InvalidElementId)
                {
                    continue;
                }

                if (!index.TryGetValue(segment.BoundaryElementId, out List<RoomLine>? bucket))
                {
                    bucket = [];
                    index[segment.BoundaryElementId] = bucket;
                }

                if (bucket.Count == 0 || !ReferenceEquals(bucket[^1], line))
                {
                    bucket.Add(line);
                }
            }
        }

        return index;
    }

    private static PlanXyIndex BuildNestedIndex(IReadOnlyList<RoomLine> lines, double padFt)
    {
        var index = new PlanXyIndex(padFt);
        for (int i = 0; i < lines.Count; i++)
        {
            index.Add(i, Envelope(lines[i], padFt));
        }

        return index;
    }

    private static XyBox Envelope(RoomLine line, double padFt)
    {
        var span = new RoomLineCornerJoin.AxisSpan(
            line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset);
        return RoomLineCornerJoin.PaddedEnvelope(span, padFt);
    }

    // Линия той же стены с противоположной стороны (встречные нормали), другого помещения, совпадающей
    // длины — и только если текущая линия уступает по числу помещений, длине, затем сумме площадей.
    // Полное равенство — обе остаются. Без односторонней уступки обе стороны находили друг друга
    // в неизменяемом индексе и обе удалялись, когда одна явно слабее.
    private static bool HasLosingOppositeSide(
        Dictionary<ElementId, List<RoomLine>> byBoundaryElement,
        RoomLine line,
        double lineLengthMm,
        int lineRoomCount,
        double lineAreaSum)
    {
        double length = line.AlongMax - line.AlongMin;
        // RoomLine.Dominant — вычисляемое свойство (пробегает Segments заново на каждое обращение),
        // не хранимое поле. line не меняется по всем segment×sibling ниже — читаем один раз.
        RoomBoundarySegment lineDominant = line.Dominant;

        foreach (RoomBoundarySegment segment in line.Segments)
        {
            if (!byBoundaryElement.TryGetValue(segment.BoundaryElementId, out List<RoomLine>? siblings))
            {
                continue;
            }

            foreach (RoomLine sibling in siblings)
            {
                if (ReferenceEquals(sibling, line))
                {
                    continue;
                }

                // Встречные нормали — обязательное условие: две линии на ОДНОЙ стороне длинной стены
                // в разных помещениях со случайно совпавшими длинами дублем друг друга не являются.
                double facing = sibling.Perpendicular.DotProduct(line.Perpendicular);
                if (facing >= 0)
                {
                    continue;
                }

                RoomBoundarySegment siblingDominant = sibling.Dominant;

                if (siblingDominant.Room.Id == lineDominant.Room.Id)
                {
                    continue;
                }

                double siblingLengthFt = sibling.AlongMax - sibling.AlongMin;
                if (Math.Abs(siblingLengthFt - length) > _sharedLengthTolerance)
                {
                    continue;
                }

                (int siblingRoomCount, double siblingAreaSum) = RoomStats(sibling);
                double siblingLengthMm = UnitManager.FootToWholeMm(siblingLengthFt);
                if (LosesByRoomsThenLengthThenArea(
                    lineRoomCount,
                    lineLengthMm,
                    lineAreaSum,
                    siblingRoomCount,
                    siblingLengthMm,
                    siblingAreaSum))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Смещённая линия:
    // 1) Либо параллель с зазором < NestedSameElementsMaxGapMm и подмножеством Id элементов (любое facing),
    // 2) Либо параллель со встречными нормалями (facing < 0) и зазором <= NestedOppositeMaxGapMm.
    // При вложенности along: в случае подмножества Id более короткая линия всегда уступает более длинной;
    // при равных длинах или встречных нормалях — уступает меньшее Rooms.Count, затем короче, затем
    // меньшая сумма площадей Rooms, затем больший inward-offset.
    private static bool LosesToNestedCover(
        RoomLine line,
        RoomLine cover,
        double lineLengthMm,
        double coverLengthMm,
        int lineRoomCount,
        int coverRoomCount,
        double lineAreaSum,
        double coverAreaSum,
        HashSet<ElementId> lineElementIds,
        HashSet<ElementId> coverElementIds)
    {
        if (!VectorHelper.IsParallel(line.Direction, cover.Direction))
        {
            return false;
        }

        (double alongMin, double alongMax, double perpOffset) = SegmentMergePredicate.ProjectInto(
            cover.Direction,
            cover.Perpendicular,
            line.Direction,
            line.Perpendicular,
            line.AlongMin,
            line.AlongMax,
            line.PerpOffset);

        double perpGapFt = Math.Abs(perpOffset - cover.PerpOffset);
        double perpGapMm = UnitManager.FootToWholeMm(perpGapFt);

        double lineStartGapMm = UnitManager.FootToWholeMm(cover.AlongMin - alongMin);
        double lineEndGapMm = UnitManager.FootToWholeMm(alongMax - cover.AlongMax);
        bool lineInsideCover = lineStartGapMm <= 0 && lineEndGapMm <= 0;
        double coverStartGapMm = UnitManager.FootToWholeMm(alongMin - cover.AlongMin);
        double coverEndGapMm = UnitManager.FootToWholeMm(cover.AlongMax - alongMax);
        bool coverInsideLine = coverStartGapMm <= 0 && coverEndGapMm <= 0;
        if (!lineInsideCover && !coverInsideLine)
        {
            return false;
        }

        double facing = cover.Perpendicular.DotProduct(line.Perpendicular);

        bool isSubsetCover = lineInsideCover
            && perpGapMm < DimensionThresholds.NestedSameElementsMaxGapMm
            && lineElementIds.IsSubsetOf(coverElementIds);

        bool isSupersetCover = coverInsideLine
            && perpGapMm < DimensionThresholds.NestedSameElementsMaxGapMm
            && coverElementIds.IsSubsetOf(lineElementIds);

        bool isOppositeCover = facing < 0
            && perpGapMm <= DimensionThresholds.NestedOppositeMaxGapMm;

        if (!isSubsetCover && !isOppositeCover)
        {
            return false;
        }

        if (isSubsetCover && coverLengthMm > lineLengthMm)
        {
            return true;
        }

        if (isSupersetCover && lineLengthMm > coverLengthMm)
        {
            return false;
        }

        if (LosesByRoomsThenLengthThenArea(
            lineRoomCount,
            lineLengthMm,
            lineAreaSum,
            coverRoomCount,
            coverLengthMm,
            coverAreaSum))
        {
            return true;
        }

        double areaDelta = Math.Abs(lineAreaSum - coverAreaSum);
        bool sameStats = lineRoomCount == coverRoomCount
            && lineLengthMm == coverLengthMm
            && areaDelta <= 1e-9;
        if (!sameStats)
        {
            return false;
        }

        return InwardOffsetMm(line) > InwardOffsetMm(cover);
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

    private static (int RoomCount, double AreaSum) RoomStats(RoomLine line)
    {
        IReadOnlyList<RoomRef> rooms = line.Rooms;
        double areaSum = rooms.Sum(static room => room.AreaFtSq);
        return (rooms.Count, areaSum);
    }

    private static double InwardOffsetMm(RoomLine line)
    {
        XYZ normal = line.Perpendicular;
        double maxAreaFtSq = line.Rooms.Max(static room => room.AreaFtSq);
        double roomAreaM2 = UnitManager.FootSqToMeterSq(maxAreaFtSq);
        double lengthFt = line.AlongMax - line.AlongMin;
        double lengthMm = UnitManager.FootToWholeMm(lengthFt);
        return DimensionThresholds.ResolveRoomOffsetMm(roomAreaM2, lengthMm, normal.X, normal.Y);
    }

    private static bool LosesByRoomsThenLengthThenArea(
        int roomCount,
        double lengthMm,
        double roomAreaSum,
        int otherRoomCount,
        double otherLengthMm,
        double otherRoomAreaSum)
    {
        if (otherRoomCount != roomCount)
        {
            return otherRoomCount > roomCount;
        }

        if (otherLengthMm != lengthMm)
        {
            return otherLengthMm > lengthMm;
        }

        double areaDelta = otherRoomAreaSum - roomAreaSum;
        return areaDelta > 1e-9;
    }
}
