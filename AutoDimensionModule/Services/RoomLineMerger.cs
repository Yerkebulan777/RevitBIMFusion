using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace AutoDimensionModule.Services;

/// <summary>
/// Единственный merge room-линий (после offset, шаг 8): общий, сквозь комнаты, жадный.
/// Категориальный отсев (в т.ч. «скрытых на виде») уже прошёл раньше (RoomBoundaryFilter.ApplyCategoryFilter),
/// поэтому здесь скрытые элементы уже отсутствуют — отдельное правило для них не нужно.
/// </summary>
public static class RoomLineMerger
{
    /// <summary>Жадно объединяет уже офсетнутые линии всех комнат. Merge может удлинить группу за порог
    /// «короткая/длинная линия» (DimensionThresholds.ResolveRoomOffsetMm) — тогда её offset пересчитывается
    /// по новой длине, и merge повторяется на пересчитанных offset'ах, пока состав групп не стабилизируется.</summary>
    public static List<RoomLine> MergeOffsetLines(IReadOnlyList<RoomLine> rawLines, ILogger? logger = null)
    {
        if (rawLines.Count == 0)
        {
            return [];
        }

        List<MergeableLineSegment<RoomLine>> mergeable = [.. rawLines.Select(BuildInitialSegment)];
        List<MergedLineGroup<RoomLine>> groups = ParallelLineMerger.Merge(
            mergeable, DimensionThresholds.FinishBoundaryMergeMm, DimensionThresholds.FinishBoundaryMergeGapMm);

        // Фикс-пойнт: члены уже смерженной группы всегда получают один и тот же пересчитанный offset,
        // поэтому следующий проход может только объединять группы дальше (никогда не разделять) —
        // число групп строго убывает или стабилизируется; цикл гарантированно завершается.
        while (true)
        {
            mergeable = [.. groups.SelectMany(RebuildGroupSegments)];

            List<MergedLineGroup<RoomLine>> nextGroups = ParallelLineMerger.Merge(
                mergeable, DimensionThresholds.FinishBoundaryMergeMm, DimensionThresholds.FinishBoundaryMergeGapMm);

            bool stable = nextGroups.Count == groups.Count;
            groups = nextGroups;

            if (stable)
            {
                break;
            }
        }

        logger?.LogDebug("merge (после offset): {Raw} офсетнутых линий → {Groups} групп", rawLines.Count, groups.Count);

        return [.. groups.Select(BuildRoomLine)];
    }

    private static MergeableLineSegment<RoomLine> BuildInitialSegment(RoomLine line) =>
        new(line.Segments[0].Segment, line.Direction, line.InwardNormal, line.AlongMin, line.AlongMax, line.MergedPerpOffset, line);

    // Один проход пересчёта: все члены группы получают заново рассчитанный (по объединённой длине) offset.
    private static IEnumerable<MergeableLineSegment<RoomLine>> RebuildGroupSegments(MergedLineGroup<RoomLine> group)
    {
        double perpOffset = ResolveGroupPerpOffset(group);

        foreach (RoomLine member in group.Payloads)
        {
            yield return new MergeableLineSegment<RoomLine>(
                member.Segments[0].Segment, group.Direction, group.Perpendicular, member.AlongMin, member.AlongMax, perpOffset, member);
        }
    }

    // Самый длинный исходный (ещё не смерженный) сегмент группы — представитель для offset (9.2)
    // и для итоговой линии (Rooms[0]/Dominant); один расчёт вместо трёх (RoomLineMerger x2 + RoomBoundaryFilter).
    private static RoomLine Dominant(MergedLineGroup<RoomLine> group) =>
        group.Payloads.OrderByDescending(static p => p.AlongMax - p.AlongMin).First();

    // Offset группы: база + поправки по таблице DimensionThresholds.ResolveRoomOffsetMm, площадь —
    // по комнате доминанты, длина — по объединённому AlongMin..AlongMax.
    private static double ResolveGroupPerpOffset(MergedLineGroup<RoomLine> group)
    {
        if (group.Payloads.Count == 1)
        {
            return group.MergedPerpOffset;
        }

        RoomLine dominant = Dominant(group);

        double mergedLengthMm = UnitManager.FootToMm(group.AlongMax - group.AlongMin);
        double roomAreaM2 = UnitManager.FootSqToMeterSq(dominant.Rooms[0].Area);
        XYZ finishMid = dominant.Dominant.Segment.Evaluate(0.5, true);

        return RoomOffsetLineBuilder.ResolveOffsetPerpCoord(finishMid, group.Perpendicular, roomAreaM2, mergedLengthMm);
    }

    private static RoomLine BuildRoomLine(MergedLineGroup<RoomLine> group)
    {
        RoomLine dominant = Dominant(group);

        // Комната представителя — первой (стабильный Rooms[0] для цвета в RoomDimensionService).
        IReadOnlyList<Room> rooms =
        [
            .. group.Payloads
                .SelectMany(static p => p.Rooms)
                .GroupBy(static r => r.Id)
                .Select(static g => g.First())
                .OrderBy(r => r.Id == dominant.Rooms[0].Id ? 0 : 1),
        ];

        IReadOnlyList<BoundarySegmentRef> segments = [.. group.Payloads.SelectMany(static p => p.Segments)];

        return new RoomLine(group.Direction, group.Perpendicular, group.MergedPerpOffset, group.AlongMin, group.AlongMax, segments, rooms, dominant.Dominant);
    }
}
