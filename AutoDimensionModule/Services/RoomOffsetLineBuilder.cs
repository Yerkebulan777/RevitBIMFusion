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
/// группировка offset-линий: сперва в пределах одной комнаты (2c), затем сквозной cross-room merge
/// поверх результата (2c') через ParallelLineMerger. После 2c' <see cref="RoomMergedLine.Rooms"/>
/// может содержать несколько помещений.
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
            PlanDimensionThresholds.FinishBoundaryMergeMm,
            static (left, right) => left.Payload.Rooms[0].Id == right.Payload.Rooms[0].Id);

        // Удлинение перед 2c': каждая per-room-линия растёт на RoomOffsetLineExtensionMm (250 мм)
        // с обоих концов вдоль своей оси — запас, чтобы концы соседних цепочек уверенно
        // перекрывались/касались через разрыв (колонна, простенок), не полагаясь только на
        // gap-порог AlongConnected.
        List<RoomMergedLine> extended = ExtendAlong(perRoom, PlanDimensionThresholds.RoomOffsetLineExtensionMm);

        // Шаг 2c': сквозной merge поверх удлинённых per-room-линий — параллельные offset-линии
        // СОСЕДНИХ помещений (напр. общий коридор, разбитый колоннами) объединяются в одну
        // цепочку через тот же тесный Δperp ≤ FinishBoundaryMergeMm (100 мм), что и 2c — иначе
        // усреднение MergedPerpOffset между ступенями ResolveRoomOffsetMm (300/500/750 мм, разброс
        // до 450 мм) увело бы линию на добрую сотню миллиметров от реальной грани стены и рвало
        // Face.Intersect у части refs. Gap вдоль оси — RoomCrossMergeGapMm (500 мм) — добирает
        // остаток разрыва сверх удлинения. canMergeExtra = null — ограничения на комнату нет.
        List<RoomMergedLine> chains = MergeLines(
            extended,
            PlanDimensionThresholds.FinishBoundaryMergeMm,
            PlanDimensionThresholds.RoomCrossMergeGapMm,
            null);

        logger?.LogInformation(
            "Шаг 2c: цепочек={ChainCount} (из {BoundaryCount} merge-сегм. → {BuiltCount} offset-линий → "
            + "{PerRoomCount} per-room, удлинение {ExtensionMm} мм → cross-room merge gap {CrossMergeMm} мм)",
            chains.Count,
            boundaries.Count,
            built.Count,
            perRoom.Count,
            PlanDimensionThresholds.RoomOffsetLineExtensionMm,
            PlanDimensionThresholds.RoomCrossMergeGapMm);

        if (chains.Count == 0 && boundaries.Count > 0)
        {
            logger?.LogWarning("Offset-цепочки не построены из {BoundaryCount} сегментов", boundaries.Count);
        }

        return chains;
    }


    /// <summary>
    /// Группировка offset-линий по (направление × полоса Δperp ≤ perpThresholdMm × along-gap ≤
    /// gapThresholdMm), опционально ограниченная той же комнатой через <paramref name="canMergeExtra"/>.
    /// Пороги раздельные: Δperp держит линию у настоящей грани стены (широкий Δperp усреднением
    /// MergedPerpOffset увёл бы её от обеих исходных граней), gap отдельно перепрыгивает разрывы вдоль
    /// оси (дверной проём в 2c, колонна в 2c'). Реюз ParallelLineMerger вместо повторной реализации
    /// merge с нуля: даёт along-gap через AlongConnected (без него собственноручный merge мог бы
    /// объединить несмежные сегменты одной комнаты, напр. разные плечи П-образной комнаты через нишу)
    /// и объединение параллельных линий по середине между их перпендикулярными проекциями.
    /// Противоположные стороны комнаты не сливаются: ParallelLineMerger.CanMerge отсекает сегменты
    /// с противонаправленным Perpendicular.
    /// Rooms результирующей линии — объединение (без дублей по Id) комнат всех вошедших групп,
    /// не только первой — иначе шаг 2c' (canMergeExtra=null, cross-room) терял бы соседние
    /// помещения, слитые в общую цепочку.
    /// </summary>
    private static List<RoomMergedLine> MergeLines(
        List<RoomMergedLine> lines,
        double perpThresholdMm,
        double gapThresholdMm,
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
            perpThresholdMm,
            gapThresholdMm,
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


    /// <summary>Растягивает каждую линию на extensionMm с обоих концов вдоль Direction.</summary>
    private static List<RoomMergedLine> ExtendAlong(List<RoomMergedLine> lines, double extensionMm)
    {
        double extension = UnitManager.MmToFoot(extensionMm);

        return [.. lines.Select(line => line with
        {
            AlongMin = line.AlongMin - extension,
            AlongMax = line.AlongMax + extension,
        })];
    }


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
