using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace AutoDimensionModule.Services;

/// <summary>
/// Смещение finish-линий внутрь помещения после merge в RoomBoundaryCollector, затем повторная
/// группировка offset-линий по (комната, направление, полоса Δperp) через ParallelLineMerger.
/// </summary>
public static class RoomOffsetLineBuilder
{
    public static List<RoomMergedLine> Build(IReadOnlyList<RoomBoundarySegment> boundaries, ILogger? logger = null)
    {
        var built = new List<RoomMergedLine>(boundaries.Count);

        foreach (RoomBoundarySegment boundary in boundaries)
        {
            if (TryBuildMergedOffsetLine(boundary, logger, out RoomMergedLine? chain))
            {
                built.Add(chain);
            }
        }

        List<RoomMergedLine> perRoom = MergeLines(
            built,
            PlanDimensionThresholds.FinishBoundaryMergeMm,
            static (left, right) => left.Payload.Rooms[0].Id == right.Payload.Rooms[0].Id);

        // Шаг 2c': сквозной merge поверх per-room-группировки — параллельные offset-линии
        // СОСЕДНИХ помещений (напр. общий коридор, разбитый колоннами) объединяются в одну
        // цепочку, если Δperp ≤ RoomCrossMergeMm. Порог шире 2c (750 − 300 = 450 мм разброс
        // ступеней ResolveRoomOffsetMm), иначе комнаты разной площади с общей стеной никогда
        // бы не слиплись. canMergeExtra = null — ограничения на комнату нет.
        List<RoomMergedLine> chains = MergeLines(perRoom, PlanDimensionThresholds.RoomCrossMergeMm, null);

        logger?.LogInformation(
            "Шаг 2c: цепочек={ChainCount} (из {BoundaryCount} merge-сегм. → {BuiltCount} offset-линий → "
            + "{PerRoomCount} per-room → cross-room merge {CrossMergeMm} мм)",
            chains.Count,
            boundaries.Count,
            built.Count,
            perRoom.Count,
            PlanDimensionThresholds.RoomCrossMergeMm);

        if (chains.Count == 0 && boundaries.Count > 0)
        {
            logger?.LogWarning("Offset-цепочки не построены из {BoundaryCount} сегментов", boundaries.Count);
        }

        return chains;
    }


    /// <summary>
    /// Группировка offset-линий по (направление × полоса Δperp ≤ thresholdMm), опционально ограниченная
    /// той же комнатой через <paramref name="canMergeExtra"/>. Реюз ParallelLineMerger вместо
    /// повторной реализации merge с нуля: даёт along-gap через AlongConnected (без него
    /// собственноручный merge мог бы объединить несмежные сегменты одной комнаты, напр. разные
    /// плечи П-образной комнаты через нишу) и объединение параллельных линий по середине между
    /// их перпендикулярными проекциями. Противоположные стороны комнаты не сливаются:
    /// ParallelLineMerger.CanMerge отсекает сегменты с противонаправленным Perpendicular.
    /// Rooms результирующей линии — объединение (без дублей по Id) комнат всех вошедших групп,
    /// не только первой — иначе шаг 2c' (canMergeExtra=null, cross-room) терял бы соседние
    /// помещения, слитые в общую цепочку.
    /// </summary>
    private static List<RoomMergedLine> MergeLines(
        List<RoomMergedLine> lines,
        double thresholdMm,
        Func<MergeableLineSegment<RoomMergedLine>, MergeableLineSegment<RoomMergedLine>, bool>? canMergeExtra)
    {
        if (lines.Count == 0)
        {
            return [];
        }

        List<MergeableLineSegment<RoomMergedLine>> mergeable = [.. lines.Select(line =>
            ParallelLineMerger.CreateSegment(BuildOffsetLine(line), line.InwardNormal, line))];

        List<MergedLineGroup<RoomMergedLine>> groups = ParallelLineMerger.Merge(
            mergeable,
            thresholdMm,
            thresholdMm,
            canMergeExtra);

        return [.. groups.Select(group => new RoomMergedLine(
            group.Direction,
            group.Perpendicular,
            group.MergedPerpOffset,
            group.AlongMin,
            group.AlongMax,
            [.. group.Payloads.SelectMany(static payload => payload.Segments)],
            MergeRooms(group.Payloads)))];
    }


    private static List<Room> MergeRooms(IReadOnlyList<RoomMergedLine> payloads) =>
        [.. payloads.SelectMany(static payload => payload.Rooms).GroupBy(static room => room.Id).Select(static group => group.First())];


    private static Line BuildOffsetLine(RoomMergedLine line)
    {
        XYZ start = (line.Direction * line.AlongMin) + (line.InwardNormal * line.MergedPerpOffset);
        XYZ end = (line.Direction * line.AlongMax) + (line.InwardNormal * line.MergedPerpOffset);

        return start.IsAlmostEqualTo(end) ? Line.CreateBound(start, start + line.Direction) : Line.CreateBound(start, end);
    }


    private static bool TryBuildMergedOffsetLine(RoomBoundarySegment boundary, ILogger? logger, out RoomMergedLine chain)
    {
        chain = null!;

        Line finish = boundary.Segment;
        XYZ start = finish.GetEndPoint(0);
        XYZ end = finish.GetEndPoint(1);
        XYZ delta = end - start;

        if (delta.IsZeroLength())
        {
            return false;
        }

        XYZ inwardNormal = GeometryHelper.ResolveRoomSideNormal(
            finish,
            boundary.Room,
            logger,
            PlanDimensionThresholds.RoomInteriorStepMm,
            PlanDimensionThresholds.RoomPolygonProbeMm);

        double roomAreaM2 = UnitManager.FootSqToMeterSq(boundary.Room.Area);
        double offsetMm = PlanDimensionThresholds.ResolveRoomOffsetMm(roomAreaM2);
        double offsetDistance = UnitManager.MmToFoot(offsetMm);

        XYZ direction = VectorHelper.CanonicalGridDirection(delta);
        XYZ mid = finish.Evaluate(0.5, true);
        double wallPerpCoord = mid.DotProduct(inwardNormal);
        double perpOffset = wallPerpCoord + offsetDistance;

        double alongStart = start.DotProduct(direction);
        double alongEnd = end.DotProduct(direction);
        double alongMin = Math.Min(alongStart, alongEnd);
        double alongMax = Math.Max(alongStart, alongEnd);

        chain = new RoomMergedLine(
            direction,
            inwardNormal,
            perpOffset,
            alongMin,
            alongMax,
            [new BoundarySegmentRef(boundary.Room, boundary.BoundaryElementId, finish)],
            [boundary.Room]);

        return true;
    }
}
