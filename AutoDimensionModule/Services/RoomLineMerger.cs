using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace AutoDimensionModule.Services;

/// <summary>Единственный merge room-линий (после offset, шаг 8): общий, сквозь комнаты, жадный — инвариант жадности и отсев описаны в Docs/AutoDimension-Rooms.md §9.</summary>
public static class RoomLineMerger
{
    /// <summary>Жадно объединяет уже офсетнутые линии всех комнат до фикс-пойнта (деталь — §9.2).</summary>
    public static List<RoomLine> MergeOffsetLines(IReadOnlyList<RoomLine> rawLines, ILogger? logger = null)
    {
        if (rawLines.Count == 0)
        {
            return [];
        }

        List<MergeableLineSegment<List<RoomLine>>> mergeable = [.. rawLines.Select(BuildInitialSegment)];

        List<MergedLineGroup<List<RoomLine>>> groups = MergePass(mergeable);
        int passes = 1;

        // Фикс-пойнт: группа сворачивается в один сегмент с общими осями, общим offset и общим
        // интервалом, поэтому следующий проход может только объединять группы дальше (никогда не
        // разделять) — число групп строго убывает или стабилизируется; цикл гарантированно завершается.
        while (true)
        {
            mergeable = [.. groups.Select(CollapseGroup)];

            List<MergedLineGroup<List<RoomLine>>> nextGroups = MergePass(mergeable);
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

        return [.. groups.Select(BuildRoomLine)];
    }

    private static List<MergedLineGroup<List<RoomLine>>> MergePass(IReadOnlyList<MergeableLineSegment<List<RoomLine>>> segments) =>
        ParallelLineMerger.Merge(segments, DimensionThresholds.FinishBoundaryMergeMm, DimensionThresholds.FinishBoundaryMergeGapMm);

    private static MergeableLineSegment<List<RoomLine>> BuildInitialSegment(RoomLine line) =>
        new(line.Segments[0].Segment, line.Direction, line.InwardNormal, line.AlongMin, line.AlongMax, line.MergedPerpOffset, [line]);

    // Группа → один сегмент следующего прохода: общие оси, offset по объединённой длине, объединённый
    // along-интервал. Раньше в проход выходил каждый член со своим интервалом — зазор мерялся по
    // отдельной грани (жадность работала только поперёк), а подставленные оси группы не соответствовали
    // сохранённому интервалу члена. Побочно: следующий проход идёт по числу групп, а не по числу граней.
    private static MergeableLineSegment<List<RoomLine>> CollapseGroup(MergedLineGroup<List<RoomLine>> group)
    {
        List<RoomLine> members = Members(group);

        return new MergeableLineSegment<List<RoomLine>>(
            members[0].Segments[0].Segment,
            group.Direction,
            group.Perpendicular,
            group.AlongMin,
            group.AlongMax,
            ResolveGroupPerpOffset(group, members),
            members);
    }

    private static List<RoomLine> Members(MergedLineGroup<List<RoomLine>> group) =>
        group.Payloads.Count == 1 ? group.Payloads[0] : [.. group.Payloads.SelectMany(static payload => payload)];

    // Самый длинный исходный (ещё не смерженный) сегмент группы — представитель для offset (9.2)
    // и для итоговой линии (Rooms[0]/Dominant); один расчёт вместо трёх.
    private static RoomLine Dominant(List<RoomLine> members)
    {
        RoomLine dominant = members[0];

        for (int idx = 1; idx < members.Count; idx++)
        {
            if (members[idx].AlongMax - members[idx].AlongMin > dominant.AlongMax - dominant.AlongMin)
            {
                dominant = members[idx];
            }
        }

        return dominant;
    }

    // Offset группы: база + поправки по таблице DimensionThresholds.ResolveRoomOffsetMm, площадь —
    // по комнате доминанты, длина — по объединённому AlongMin..AlongMax.
    private static double ResolveGroupPerpOffset(MergedLineGroup<List<RoomLine>> group, List<RoomLine> members)
    {
        if (members.Count == 1)
        {
            return group.MergedPerpOffset;
        }

        RoomLine dominant = Dominant(members);

        double mergedLengthMm = UnitManager.FootToMm(group.AlongMax - group.AlongMin);
        double roomAreaM2 = UnitManager.FootSqToMeterSq(dominant.Rooms[0].Area);
        XYZ finishMid = dominant.Dominant.Segment.Evaluate(0.5, true);

        return RoomOffsetLineBuilder.ResolveOffsetPerpCoord(finishMid, group.Perpendicular, roomAreaM2, mergedLengthMm);
    }

    private static RoomLine BuildRoomLine(MergedLineGroup<List<RoomLine>> group)
    {
        List<RoomLine> members = Members(group);
        RoomLine dominant = Dominant(members);

        // Вес группы — минимальный (самый приоритетный) из членов: слабая грань внутри ряда работает
        // мостом, но не тянет всю линию под свой жёсткий порог отсева.
        BoundaryWeight weight = members.Min(static member => member.Weight);

        // Дедуп комнат по Id, доминанта — первой (стабильный Rooms[0] для цвета в RoomDimensionService).
        ElementId dominantRoomId = dominant.Rooms[0].Id;

        IReadOnlyList<Room> rooms =
        [
            .. members
                .SelectMany(static member => member.Rooms)
                .GroupBy(static room => room.Id)
                .Select(static grouped => grouped.First())
                .OrderBy(room => room.Id == dominantRoomId ? 0 : 1),
        ];

        IReadOnlyList<BoundarySegmentRef> segments = [.. members.SelectMany(static member => member.Segments)];

        // WHY: MergedPerpOffset (взвешенный центроид, §9.1) — позиция отрисовки, ResolveGroupPerpOffset
        // (таблица ResolveRoomOffsetMm) — позиция для merge-решения между проходами. Разные формулы
        // намеренно: центроид честно усредняет все офсетнутые грани, таблица — ступенчатая логика
        // с порогами площади/длины для каскадирования merge.
        return new RoomLine(
            group.Direction, group.Perpendicular, group.MergedPerpOffset, group.AlongMin, group.AlongMax,
            weight, segments, rooms, dominant.Dominant);
    }
}
