using System.Text;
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

    public static List<RoomLine> Apply(IReadOnlyList<RoomLine> mergedLines, ILogger? logger = null)
    {
        // Индекс строится только по линиям, прошедшим порог длины: иначе HasLosingOppositeSide
        // может сравнить выжившую линию с кандидатом, который сам будет удалён — обе стороны shared-
        // стены исчезнут (C1). 9.4a тоже смотрит только этот список: покрывающая должна пройти 9.3.
        var lengthPassed = new List<RoomLine>(mergedLines.Count);
        var shortIds = new StringBuilder(100);
        var sharedIds = new StringBuilder(100);
        var nestedIds = new StringBuilder(100);
        int filteredShort = 0;

        foreach (RoomLine line in mergedLines)
        {
            if (UnitManager.FootToWholeMm(line.AlongMax - line.AlongMin) < DimensionThresholds.MinLengthMmForWeight(line.Weight))
            {
                filteredShort++;
                RoomLineLog.AppendLineIds(shortIds, line);
                continue;
            }

            lengthPassed.Add(line);
        }

        Dictionary<ElementId, List<RoomLine>> byBoundaryElement = BuildBoundaryElementIndex(lengthPassed);

        var final = new List<RoomLine>(lengthPassed.Count);
        int filteredSharedSmall = 0;
        int filteredNested = 0;

        foreach (RoomLine line in lengthPassed)
        {
            if (UnitManager.FootSqToMeterSq(line.Dominant.Room.Area) < DimensionThresholds.SmallRoomAreaM2 && HasLosingOppositeSide(byBoundaryElement, line))
            {
                filteredSharedSmall++;
                RoomLineLog.AppendLineIds(sharedIds, line);
                continue;
            }

            if (lengthPassed.Any(cover => !ReferenceEquals(cover, line) && LosesToNestedCover(line, cover)))
            {
                filteredNested++;
                RoomLineLog.AppendLineIds(nestedIds, line);
                continue;
            }

            final.Add(line);
        }

        logger?.LogDebug(
            "отсев линий: {Merged}→{Final}; коротких по весу {Short}, дублей shared {SharedSmall}, вложенных встречных {Nested}",
            mergedLines.Count,
            final.Count,
            filteredShort,
            filteredSharedSmall,
            filteredNested);
        RoomLineLog.LogIds(logger, "room-drop short", filteredShort, shortIds);
        RoomLineLog.LogIds(logger, "room-drop shared", filteredSharedSmall, sharedIds);
        RoomLineLog.LogIds(logger, "room-drop nested", filteredNested, nestedIds);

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

                if (sibling.Dominant.Room.Id == line.Dominant.Room.Id)
                {
                    continue;
                }

                if (Math.Abs(sibling.AlongMax - sibling.AlongMin - length) > _sharedLengthTolerance)
                {
                    continue;
                }

                if (LosesTo(line, sibling))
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
    private static bool LosesTo(RoomLine line, RoomLine sibling)
    {
        double lineArea = line.Dominant.Room.Area;
        double siblingArea = sibling.Dominant.Room.Area;

        return Math.Abs(siblingArea - lineArea) > 1e-9
            ? siblingArea > lineArea
            : string.CompareOrdinal(sibling.Dominant.Room.UniqueId, line.Dominant.Room.UniqueId) < 0;
    }

    // Короткая (или равная с большим inward-offset) смещённая линия: параллель, встречные нормали,
    // зазор <= 1500 мм, along целиком внутри покрывающей. Равные длина и offset — никто не выбывает.
    private static bool LosesToNestedCover(RoomLine line, RoomLine cover)
    {
        if (!SegmentMergePredicate.AreParallel(line.Direction, cover.Direction, Math.Sin(RoomLineMergeOrdering.BucketDegrees * Math.PI / 180.0)))
        {
            return false;
        }

        if (cover.Perpendicular.Dot(line.Perpendicular) >= 0)
        {
            return false;
        }

        double lineLengthMm = UnitManager.FootToWholeMm(line.AlongMax - line.AlongMin);
        double coverLengthMm = UnitManager.FootToWholeMm(cover.AlongMax - cover.AlongMin);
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

        return UnitManager.FootToWholeMm(Math.Abs(perpOffset - cover.PerpOffset)) <= DimensionThresholds.NestedOppositeMaxGapMm && UnitManager.FootToWholeMm(cover.AlongMin - alongMin) <= 0
            && UnitManager.FootToWholeMm(alongMax - cover.AlongMax) <= 0 && (lineLengthMm < coverLengthMm || InwardOffsetMm(line) > InwardOffsetMm(cover));
    }

    private static double InwardOffsetMm(RoomLine line)
    {
        XYZ normal = TopologyXyz.ToXyz(line.Perpendicular);
        return DimensionThresholds.ResolveRoomOffsetMm(UnitManager.FootSqToMeterSq(line.Rooms.Max(static room => room.Area)), UnitManager.FootToWholeMm(line.AlongMax - line.AlongMin), normal.X, normal.Y);
    }
}
