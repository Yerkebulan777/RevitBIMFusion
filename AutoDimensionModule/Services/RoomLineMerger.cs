using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineMerger
{
    public static List<RoomLine> MergeOffsetLines(IReadOnlyList<RoomLine> rawLines, ILogger? logger = null)
    {
        if (rawLines.Count == 0)
        {
            return [];
        }

        double parallelOffsetFt = UnitManager.MmToFoot(DimensionThresholds.FinishBoundaryMergeMm);
        double overlapParallelOffsetFt = UnitManager.MmToFoot(DimensionThresholds.FinishBoundaryMergeOverlapPerpMm);
        double collinearGapFt = UnitManager.MmToFoot(DimensionThresholds.FinishBoundaryMergeGapMm);

        List<MergedLine<RoomPayload>> groups = GeometryUtils.ParallelLineMerger.Merge(
            rawLines.Select(static line => line.ToMerged()).ToList(),
            parallelOffsetFt,
            overlapParallelOffsetFt,
            collinearGapFt);
        int passes = 1;

        // Фикс-пойнт: группа сворачивается в один сегмент с общими осями, общим offset и общим
        // интервалом, поэтому следующий проход может только объединять группы дальше (никогда не
        // разделять) — число групп строго убывает или стабилизируется; цикл гарантированно завершается.
        while (true)
        {
            List<MergedLine<RoomPayload>> mergeable = groups.Select(CollapseGroup).ToList();

            List<MergedLine<RoomPayload>> nextGroups = GeometryUtils.ParallelLineMerger.Merge(
                mergeable,
                parallelOffsetFt,
                overlapParallelOffsetFt,
                collinearGapFt);
            passes++;

            bool stable = nextGroups.Count == groups.Count;
            groups = nextGroups;

            if (stable)
            {
                break;
            }
        }

        logger?.LogDebug(
            "merge (после offset): {Raw} офсетнутых линий → {Groups} групп за {Passes} проход(ов)",
            rawLines.Count,
            groups.Count,
            passes);

        return groups.Select(BuildRoomLine).ToList();
    }

    // Группа → один сегмент следующего прохода: общие оси, offset по объединённой длине, объединённый
    // along-интервал. Раньше в проход выходил каждый член со своим интервалом — зазор мерялся по
    // отдельной грани (жадность работала только поперёк), а подставленные оси группы не соответствовали
    // сохранённому интервалу члена. Побочно: следующий проход идёт по числу групп, а не по числу граней.
    // Payloads группы уже плоский список (ParallelLineMerger.Merge сам конкатенирует Payloads членов) —
    // группу в payload второй раз не оборачиваем, меняем только PerpOffset на табличный.
    private static MergedLine<RoomPayload> CollapseGroup(MergedLine<RoomPayload> group)
    {
        IReadOnlyList<RoomPayload> payloads = group.Payloads;
        RoomPayload dominant = Dominant(payloads);

        return new MergedLine<RoomPayload>(
            group.Direction,
            group.Perpendicular,
            group.AlongMin,
            group.AlongMax,
            ResolveGroupPerpOffset(group, payloads, dominant).PerpOffset,
            payloads);
    }

    // Самая длинная исходная грань группы — представитель для offset и для итоговой линии
    // (Rooms[0]/Dominant); один расчёт вместо трёх.
    private static RoomPayload Dominant(IReadOnlyList<RoomPayload> payloads)
    {
        RoomPayload dominant = payloads[0];

        for (int idx = 1; idx < payloads.Count; idx++)
        {
            if (payloads[idx].Dominant.Segment.Length > dominant.Dominant.Segment.Length)
            {
                dominant = payloads[idx];
            }
        }

        return dominant;
    }

    // Offset группы: база + поправки по таблице DimensionThresholds.ResolveRoomOffsetMm, площадь —
    // по комнате доминанты, длина — по объединённому AlongMin..AlongMax.
    private static (double PerpOffset, double OffsetMm) ResolveGroupPerpOffset(
        MergedLine<RoomPayload> group, IReadOnlyList<RoomPayload> payloads, RoomPayload dominant)
    {
        if (payloads.Count == 1)
        {
            return (group.PerpOffset, dominant.OffsetMm);
        }

        double mergedLengthMm = UnitManager.FootToWholeMm(group.AlongMax - group.AlongMin);
        double roomAreaM2 = UnitManager.FootSqToMeterSq(dominant.Rooms[0].Area);
        XYZ finishMid = dominant.Dominant.Segment.Evaluate(0.5, true);

        return RoomOffsetLineBuilder.ResolveOffsetPerpCoord(
            finishMid, TopologyXyz.ToXyz(group.Perpendicular), roomAreaM2, mergedLengthMm);
    }

    private static RoomLine BuildRoomLine(MergedLine<RoomPayload> group)
    {
        IReadOnlyList<RoomPayload> payloads = group.Payloads;
        RoomPayload dominant = Dominant(payloads);

        // Вес группы — минимальный (самый приоритетный) из членов: слабая грань внутри ряда работает
        // мостом, но не тянет всю линию под свой жёсткий порог отсева.
        BoundaryWeight weight = payloads.Min(static payload => payload.Weight);

        // Дедуп комнат по Id, доминанта — первой (стабильный Rooms[0] для цвета в RoomDimensionService).
        ElementId dominantRoomId = dominant.Rooms[0].Id;

        IReadOnlyList<Room> rooms =
        [
            .. payloads
                .SelectMany(static payload => payload.Rooms)
                .GroupBy(static room => room.Id)
                .Select(static grouped => grouped.First())
                .OrderBy(room => room.Id == dominantRoomId ? 0 : 1),
        ];

        IReadOnlyList<RoomBoundarySegment> segments = [.. payloads.SelectMany(static payload => payload.Segments)];

        // OffsetMm группы — пересчёт таблицы ResolveRoomOffsetMm по объединённой длине (площадь — комната
        // доминанта), тот же расчёт, что использовался для merge-решения между проходами.
        double offsetMm = ResolveGroupPerpOffset(group, payloads, dominant).OffsetMm;

        var payload = new RoomPayload(offsetMm, weight, segments, rooms, dominant.Dominant);

        // WHY: group.PerpOffset (взвешенный центроид, из ParallelLineMerger.Merge) — позиция отрисовки,
        // ResolveGroupPerpOffset (таблица ResolveRoomOffsetMm) — позиция для merge-решения между
        // проходами. Разные формулы намеренно: центроид честно усредняет все офсетнутые грани, таблица
        // — ступенчатая логика с порогами площади/длины для каскадирования merge.
        return new RoomLine(
            group.Direction,
            group.Perpendicular,
            group.AlongMin,
            group.AlongMax,
            group.PerpOffset,
            [payload]);
    }
}
