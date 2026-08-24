using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryFilter
{
    private static readonly double _sharedLengthTolerance = UnitManager.MmToFoot(DimensionThresholds.SharedBoundaryLengthToleranceMm);

    // Стадия 07: shared-дубли (6.2) + вложенные встречные (6.3), затем отсев по длине/весу.
    public static List<RoomLine> Apply(IReadOnlyList<RoomLine> holeResolvedLines, DimLog log)
    {
        var alongLengthMm = new List<double>(holeResolvedLines.Count);
        var roomCounts = new List<int>(holeResolvedLines.Count);
        var roomAreaSums = new List<double>(holeResolvedLines.Count);
        foreach (RoomLine line in holeResolvedLines)
        {
            alongLengthMm.Add(UnitManager.FootToWholeMm(line.AlongMax - line.AlongMin));
            (int roomCount, double areaSum) = RoomStats(line);
            roomCounts.Add(roomCount);
            roomAreaSums.Add(areaSum);
        }

        Dictionary<ElementId, List<RoomLine>> byBoundaryElement = BuildBoundaryElementIndex(holeResolvedLines);

        var final = new List<RoomLine>(holeResolvedLines.Count);
        int filteredSharedSmall = 0;
        int filteredNested = 0;
        int filteredWeight = 0;

        for (int lineIndex = 0; lineIndex < holeResolvedLines.Count; lineIndex++)
        {
            RoomLine line = holeResolvedLines[lineIndex];
            double lineLengthMm = alongLengthMm[lineIndex];

            if (RoomBoundaryCullPolicy.ShouldCullSharedDuplicate(lineLengthMm)
                && UnitManager.FootSqToMeterSq(line.Dominant.Room.Area) < DimensionThresholds.SmallRoomAreaM2
                && HasLosingOppositeSide(
                    byBoundaryElement,
                    line,
                    lineLengthMm,
                    roomCounts[lineIndex],
                    roomAreaSums[lineIndex]))
            {
                LogDroppedLine(log, "shared", line, lineLengthMm);
                filteredSharedSmall++;
                continue;
            }

            double? lineInwardOffsetMm = null;
            RoomLine? cover = null;

            for (int coverIndex = 0; coverIndex < holeResolvedLines.Count; coverIndex++)
            {
                if (coverIndex != lineIndex
                    && LosesToNestedCover(
                        line,
                        holeResolvedLines[coverIndex],
                        lineLengthMm,
                        alongLengthMm[coverIndex],
                        roomCounts[lineIndex],
                        roomCounts[coverIndex],
                        roomAreaSums[lineIndex],
                        roomAreaSums[coverIndex],
                        ref lineInwardOffsetMm))
                {
                    cover = holeResolvedLines[coverIndex];
                    break;
                }
            }

            if (cover is not null)
            {
                LogDroppedLine(log, "nested", line, lineLengthMm, cover);
                filteredNested++;
                continue;
            }

            if (RoomBoundaryCullPolicy.ShouldCullByWeight(lineLengthMm, line.Weight.MinLengthMmForWeight()))
            {
                if (log.DebugEnabled)
                {
                    log.Logger?.LogDebug(
                        "room-drop short: {Reason}, ids {Ids}",
                        FormatShortReason(line, (int)lineLengthMm),
                        FormatShortIds(line));
                }

                filteredWeight++;
                continue;
            }

            final.Add(line);
        }

        log.Logger?.LogDebug(
            "line cull: {HoleResolved}→{Final}; shared {SharedSmall}, nested {Nested}, weight {Weight}",
            holeResolvedLines.Count,
            final.Count,
            filteredSharedSmall,
            filteredNested,
            filteredWeight);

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
                if (sibling.Perpendicular.Dot(line.Perpendicular) >= 0)
                {
                    continue;
                }

                RoomBoundarySegment siblingDominant = sibling.Dominant;

                if (siblingDominant.Room.Id == lineDominant.Room.Id)
                {
                    continue;
                }

                if (Math.Abs(sibling.AlongMax - sibling.AlongMin - length) > _sharedLengthTolerance)
                {
                    continue;
                }

                (int siblingRoomCount, double siblingAreaSum) = RoomStats(sibling);
                if (RoomBoundaryCullPolicy.LosesByRoomsThenLengthThenArea(
                    lineRoomCount,
                    lineLengthMm,
                    lineAreaSum,
                    siblingRoomCount,
                    UnitManager.FootToWholeMm(sibling.AlongMax - sibling.AlongMin),
                    siblingAreaSum))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Смещённая линия: параллель, встречные нормали, зазор <= NestedOppositeMaxGapMm, along одной
    // целиком внутри другой. Выбывает меньшее Rooms.Count, при равенстве — короче, затем меньшая
    // сумма площадей Rooms, затем больший inward-offset. Равные все — никто не выбывает.
    // Длины/счётчики/площади кэширует Apply.
    private static bool LosesToNestedCover(
        RoomLine line,
        RoomLine cover,
        double lineLengthMm,
        double coverLengthMm,
        int lineRoomCount,
        int coverRoomCount,
        double lineAreaSum,
        double coverAreaSum,
        ref double? lineInwardOffsetMm)
    {
        if (!VectorHelper.IsParallel(line.Direction, cover.Direction))
        {
            return false;
        }

        if (cover.Perpendicular.Dot(line.Perpendicular) >= 0)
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

        if (!RoomBoundaryCullPolicy.IsNestedOffsetGapAllowed(UnitManager.FootToWholeMm(Math.Abs(perpOffset - cover.PerpOffset))))
        {
            return false;
        }

        bool lineInsideCover = UnitManager.FootToWholeMm(cover.AlongMin - alongMin) <= 0
            && UnitManager.FootToWholeMm(alongMax - cover.AlongMax) <= 0;
        bool coverInsideLine = UnitManager.FootToWholeMm(alongMin - cover.AlongMin) <= 0
            && UnitManager.FootToWholeMm(cover.AlongMax - alongMax) <= 0;
        return (lineInsideCover || coverInsideLine) && (RoomBoundaryCullPolicy.LosesByRoomsThenLengthThenArea(
            lineRoomCount,
            lineLengthMm,
            lineAreaSum,
            coverRoomCount,
            coverLengthMm,
            coverAreaSum) || (lineRoomCount == coverRoomCount
            && lineLengthMm == coverLengthMm
            && Math.Abs(lineAreaSum - coverAreaSum) <= 1e-9
            && (lineInwardOffsetMm ??= InwardOffsetMm(line)) > InwardOffsetMm(cover)));
    }

    private static (int RoomCount, double AreaSum) RoomStats(RoomLine line)
    {
        IReadOnlyList<Room> rooms = line.Rooms;
        return (rooms.Count, rooms.Sum(static room => room.Area));
    }

    // Строки дропа — только под Debug: FormatLineRefs (SortedSet + Join) не нужен без записи.
    private static void LogDroppedLine(DimLog log, string reason, RoomLine line, double lengthMm, RoomLine? cover = null)
    {
        if (!log.DebugEnabled)
        {
            return;
        }

        (string rooms, string ids) = FormatLineRefs(line);
        if (cover is null)
        {
            log.Logger?.LogDebug(
                "room-drop final: {Reason}, {LengthMm} mm, rooms {Rooms}, ids {Ids}",
                reason,
                lengthMm,
                rooms,
                ids);
            return;
        }

        (string coverRooms, string coverIds) = FormatLineRefs(cover);
        log.Logger?.LogDebug(
            "room-drop final: {Reason}, {LengthMm} mm, rooms {Rooms}, ids {Ids}; cover {CoverLengthMm} mm, rooms {CoverRooms}, ids {CoverIds}",
            reason,
            lengthMm,
            rooms,
            ids,
            UnitManager.FootToWholeMm(cover.AlongMax - cover.AlongMin),
            coverRooms,
            coverIds);
    }

    private static (string Rooms, string Ids) FormatLineRefs(RoomLine line)
    {
        var roomIds = new SortedSet<long>();
        var elementIds = new SortedSet<long>();

        foreach (RoomBoundarySegment segment in line.Segments)
        {
            _ = roomIds.Add(TopologyXyz.GetRawElementId(segment.Room.Id));
            if (segment.BoundaryElementId != ElementId.InvalidElementId)
            {
                _ = elementIds.Add(TopologyXyz.GetRawElementId(segment.BoundaryElementId));
            }
        }

        return (string.Join(",", roomIds), string.Join(",", elementIds));
    }

    private static string FormatShortReason(RoomLine line, int lengthMm)
    {
        double minMm = line.Weight.MinLengthMmForWeight();
        return double.IsPositiveInfinity(minMm)
            ? $"{line.Weight} always"
            : $"{line.Weight} {lengthMm} mm < {(int)minMm} mm";
    }

    private static string FormatShortIds(RoomLine line)
    {
        string ids = FormatLineRefs(line).Ids;
        return ids.Length == 0 ? "-" : ids.Replace(',', '/');
    }

    private static double InwardOffsetMm(RoomLine line)
    {
        XYZ normal = TopologyXyz.ToXyz(line.Perpendicular);
        return DimensionThresholds.ResolveRoomOffsetMm(UnitManager.FootSqToMeterSq(line.Rooms.Max(static room => room.Area)), UnitManager.FootToWholeMm(line.AlongMax - line.AlongMin), normal.X, normal.Y);
    }
}
