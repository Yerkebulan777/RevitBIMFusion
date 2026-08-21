using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryFilter
{
    private static readonly double _sharedLengthTolerance = UnitManager.MmToFoot(DimensionThresholds.SharedBoundaryLengthToleranceMm);

    // Стадия 06: shared-дубли (6.2) + вложенные встречные (6.3), после hole-пар. Отсев по длине/весу
    // (бывший 6.1) переехал в стадию 07 — там же, где дотяг до стены, одним проходом.
    public static List<RoomLine> Apply(IReadOnlyList<RoomLine> holeResolvedLines, DimLog log)
    {
        var alongLengthMm = new List<double>(holeResolvedLines.Count);
        foreach (RoomLine line in holeResolvedLines)
        {
            alongLengthMm.Add(UnitManager.FootToWholeMm(line.AlongMax - line.AlongMin));
        }

        Dictionary<ElementId, List<RoomLine>> byBoundaryElement = BuildBoundaryElementIndex(holeResolvedLines);

        var final = new List<RoomLine>(holeResolvedLines.Count);
        int filteredSharedSmall = 0;
        int filteredNested = 0;

        for (int lineIndex = 0; lineIndex < holeResolvedLines.Count; lineIndex++)
        {
            RoomLine line = holeResolvedLines[lineIndex];
            double lineLengthMm = alongLengthMm[lineIndex];

            if (RoomBoundaryCullPolicy.ShouldCullSharedDuplicate(lineLengthMm)
                && UnitManager.FootSqToMeterSq(line.Dominant.Room.Area) < DimensionThresholds.SmallRoomAreaM2
                && HasLosingOppositeSide(byBoundaryElement, line))
            {
                LogDroppedLine(log, "shared", line, lineLengthMm);
                filteredSharedSmall++;
                continue;
            }

            double? lineInwardOffsetMm = null;
            bool nested = false;

            for (int coverIndex = 0; coverIndex < holeResolvedLines.Count; coverIndex++)
            {
                if (coverIndex != lineIndex && LosesToNestedCover(line, holeResolvedLines[coverIndex], lineLengthMm, alongLengthMm[coverIndex], ref lineInwardOffsetMm))
                {
                    nested = true;
                    break;
                }
            }

            if (nested)
            {
                LogDroppedLine(log, "nested", line, lineLengthMm);
                filteredNested++;
                continue;
            }

            final.Add(line);
        }

        log.Logger?.LogDebug(
            "line cull: {HoleResolved}→{Final}; shared duplicates {SharedSmall}, nested opposite {Nested}",
            holeResolvedLines.Count,
            final.Count,
            filteredSharedSmall,
            filteredNested);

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
    // длины — и только если текущая линия уступает ей по правилу «остаётся одна». Без правила уступки
    // обе стороны находили друг друга в неизменяемом индексе и обе удалялись: стена между двумя малыми
    // помещениями исчезала целиком.
    private static bool HasLosingOppositeSide(Dictionary<ElementId, List<RoomLine>> byBoundaryElement, RoomLine line)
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

                if (LosesTo(lineDominant, siblingDominant))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Из пары дублей остаётся ровно один: большее помещение, при равных площадях (типовые комнаты —
    // обычное дело) — меньший UniqueId. Сравнение по UniqueId, а не по ElementId: числовой доступ к Id
    // различается между Revit 2019/2024+, строка стабильна во всех версиях.
    private static bool LosesTo(RoomBoundarySegment lineDominant, RoomBoundarySegment siblingDominant)
    {
        double lineArea = lineDominant.Room.Area;
        double siblingArea = siblingDominant.Room.Area;

        return Math.Abs(siblingArea - lineArea) > 1e-9
            ? siblingArea > lineArea
            : string.CompareOrdinal(siblingDominant.Room.UniqueId, lineDominant.Room.UniqueId) < 0;
    }

    // Короткая (или равная с большим inward-offset) смещённая линия: параллель, встречные нормали,
    // зазор <= 1000 мм, along целиком внутри покрывающей. Равные длина и offset — никто не выбывает.
    // lineLengthMm/coverLengthMm/lineInwardOffsetMm приходят от вызывающего кода: обе линии не меняются
    // по всем парам в переборе Apply, пересчитывать FootToWholeMm на каждую пару не нужно.
    private static bool LosesToNestedCover(RoomLine line, RoomLine cover, double lineLengthMm, double coverLengthMm, ref double? lineInwardOffsetMm)
    {
        if (!SegmentMergePredicate.AreParallel(line.Direction, cover.Direction, RoomLineAngleTolerance.MergePairParallelSin))
        {
            return false;
        }

        if (cover.Perpendicular.Dot(line.Perpendicular) >= 0)
        {
            return false;
        }

        if (lineLengthMm > coverLengthMm)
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

        return RoomBoundaryCullPolicy.IsNestedOffsetGapAllowed(UnitManager.FootToWholeMm(Math.Abs(perpOffset - cover.PerpOffset))) && UnitManager.FootToWholeMm(cover.AlongMin - alongMin) <= 0
            && UnitManager.FootToWholeMm(alongMax - cover.AlongMax) <= 0 && (lineLengthMm < coverLengthMm || (lineInwardOffsetMm ??= InwardOffsetMm(line)) > InwardOffsetMm(cover));
    }

    private static void LogDroppedLine(DimLog log, string reason, RoomLine line, double lengthMm)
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

        log.Logger?.LogDebug(
            "room-drop final: {Reason}, {LengthMm} mm, rooms {Rooms}, ids {Ids}",
            reason,
            lengthMm,
            string.Join(",", roomIds),
            string.Join(",", elementIds));
    }

    private static double InwardOffsetMm(RoomLine line)
    {
        XYZ normal = TopologyXyz.ToXyz(line.Perpendicular);
        return DimensionThresholds.ResolveRoomOffsetMm(UnitManager.FootSqToMeterSq(line.Rooms.Max(static room => room.Area)), UnitManager.FootToWholeMm(line.AlongMax - line.AlongMin), normal.X, normal.Y);
    }
}
