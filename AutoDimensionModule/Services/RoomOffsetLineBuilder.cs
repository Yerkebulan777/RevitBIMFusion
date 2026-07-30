using Autodesk.Revit.DB;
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
    private static readonly double _offsetDistance = UnitManager.MmToFoot(PlanDimensionThresholds.RoomOffsetMm);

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

        List<RoomMergedLine> chains = GroupByRoomDirectionOffset(built);

        logger?.LogInformation(
            "Шаг 2c: цепочек={Count} (из {BoundaryCount} merge-сегм. → {BuiltCount} offset-линий, смещение {OffsetMm} мм)",
            chains.Count,
            boundaries.Count,
            built.Count,
            PlanDimensionThresholds.RoomOffsetMm);

        if (chains.Count == 0 && boundaries.Count > 0)
        {
            logger?.LogWarning("Offset-цепочки не построены из {BoundaryCount} сегментов", boundaries.Count);
        }

        return chains;
    }


    /// <summary>
    /// Одна offset-линия на (комната × каноническое направление × полоса Δperp) — иначе комната
    /// с несколькими finish-сегментами одной стороны (напр. разрыв на дверной проём) даёт
    /// отдельную короткую цепочку на каждый сегмент вместо одной цепочки на сторону. Реюз
    /// ParallelLineMerger вместо повторной реализации merge с нуля: даёт along-gap через
    /// AlongConnected (без него собственноручный merge мог бы объединить несмежные сегменты
    /// одной комнаты, напр. разные плечи П-образной комнаты через нишу) и общий
    /// MergedLinePosition.Middle вместо последовательного попарного усреднения смещения.
    /// Доп. условие InwardNormal.DotProduct &gt; 0 не даёт объединить противоположные стороны
    /// комнаты (напр. узкую шахту), совпавшие по offset-полосе.
    /// </summary>
    private static List<RoomMergedLine> GroupByRoomDirectionOffset(List<RoomMergedLine> lines)
    {
        if (lines.Count == 0)
        {
            return [];
        }

        List<MergeableLineSegment<RoomMergedLine>> mergeable = [.. lines.Select(line =>
            ParallelLineMerger.CreateSegment(BuildOffsetLine(line), line.InwardNormal, line))];

        List<MergedLineGroup<RoomMergedLine>> groups = ParallelLineMerger.Merge(
            mergeable,
            PlanDimensionThresholds.FinishBoundaryMergeMm,
            PlanDimensionThresholds.FinishBoundaryMergeMm,
            MergedLinePosition.Middle,
            static (left, right) =>
                left.Payload.Rooms[0].Id == right.Payload.Rooms[0].Id &&
                left.Payload.InwardNormal.DotProduct(right.Payload.InwardNormal) > 0);

        return [.. groups.Select(group => new RoomMergedLine(
            group.Direction,
            group.Perpendicular,
            group.MergedPerpOffset,
            group.AlongMin,
            group.AlongMax,
            [.. group.Payloads.SelectMany(static payload => payload.Segments)],
            group.Payloads[0].Rooms))];
    }


    private static Line BuildOffsetLine(RoomMergedLine line)
    {
        XYZ start = (line.Direction * line.AlongMin) + (line.InwardNormal * line.MergedPerpOffset);
        XYZ end = (line.Direction * line.AlongMax) + (line.InwardNormal * line.MergedPerpOffset);

        return start.IsAlmostEqualTo(end) ? Line.CreateBound(start, start + line.Direction) : Line.CreateBound(start, end);
    }


    /// <summary>Offset-линия для отладки (тот же расчёт, что production).</summary>
    public static Line? TryBuildOffsetLine(RoomBoundarySegment boundary, ILogger? logger = null)
    {
        if (TryBuildMergedOffsetLine(boundary, logger, out RoomMergedLine? chain))
        {
            XYZ start = (chain.Direction * chain.AlongMin) + (chain.InwardNormal * chain.MergedPerpOffset);
            XYZ end = (chain.Direction * chain.AlongMax) + (chain.InwardNormal * chain.MergedPerpOffset);

            return start.IsAlmostEqualTo(end) ? null : Line.CreateBound(start, end);
        }

        return null;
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

        XYZ direction = VectorHelper.CanonicalGridDirection(delta);
        XYZ mid = finish.Evaluate(0.5, true);
        double wallPerpCoord = mid.DotProduct(inwardNormal);
        double perpOffset = wallPerpCoord + _offsetDistance;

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
