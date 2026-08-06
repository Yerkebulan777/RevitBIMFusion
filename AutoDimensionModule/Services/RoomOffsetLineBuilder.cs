using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace AutoDimensionModule.Services;

/// <summary>
/// Шаги 2c–2c' (AutoDimension.md §2c–2c'): смещение finish-линий внутрь помещения после merge
/// в RoomBoundaryCollector — inward-нормаль (2c.1), отступ по таблице (2c.2), per-room линия (2c.3),
/// группировка внутри комнаты (2c.4), удлинение 150 мм (2c.5); затем сквозной cross-room merge (2c')
/// через ParallelLineMerger. После 2c' <see cref="RoomLine.Rooms"/> может содержать несколько помещений.
/// </summary>
public static class RoomOffsetLineBuilder
{
    /// <summary>Шаг 2c (AutoDimension.md §2c, подшаги 2c.1–2c.5) + 2c': пайплайн offset-линий до сквозных цепочек.</summary>
    public static List<RoomLine> Build(IReadOnlyList<RoomBoundarySegment> boundaries, ILogger? logger = null)
    {
        var built = new List<RoomLine>(boundaries.Count);

        foreach (RoomBoundarySegment boundary in boundaries)
        {
            if (TryBuildMergedOffsetLine(boundary, logger, out RoomLine? chain))
            {
                built.Add(chain);
            }
        }

        List<RoomLine> perRoom = MergeLines(
            built,
            DimensionThresholds.RoomOffsetMergeMm,
            DimensionThresholds.RoomOffsetMergeMm,
            static (left, right) => left.Payload.Rooms[0].Id == right.Payload.Rooms[0].Id);

        // Удлинение перед 2c': каждая per-room-линия растёт на RoomOffsetLineExtensionMm (150 мм)
        // с обоих концов вдоль своей оси — запас, чтобы концы соседних цепочек уверенно
        // перекрывались/касались через разрыв (колонна, простенок), не полагаясь только на
        // gap-порог AlongConnected.
        List<RoomLine> extended = ExtendAlong(perRoom, DimensionThresholds.RoomOffsetLineExtensionMm);

        // Шаг 2c': сквозной merge поверх удлинённых per-room-линий — параллельные offset-линии
        // СОСЕДНИХ помещений (напр. общий коридор, разбитый колоннами) объединяются в одну
        // цепочку через тот же Δperp ≤ RoomOffsetMergeMm (300 мм), что и 2c: при разных ступенях
        // ResolveRoomOffsetMm (350/400/500/600 мм) разность offset-линий соседей до 300 мм, и середина
        // MergedPerpOffset отстоит до 150 мм от каждой грани — для debug-линий (2d) приемлемо,
        // реальная расстановка цепляет refs к граням, а не к MergedPerpOffset.
        // Gap вдоль оси — RoomCrossMergeGapMm (500 мм) — добирает остаток разрыва сверх удлинения.
        // canMergeExtra = null — ограничения на комнату нет.
        List<RoomLine> chains = MergeLines(extended,
            DimensionThresholds.RoomOffsetMergeMm,
            DimensionThresholds.RoomCrossMergeGapMm,
            null);

        if (chains.Count == 0 && boundaries.Count > 0)
        {
            logger?.LogWarning("Offset-цепочки не построены из {BoundaryCount} сегментов", boundaries.Count);
        }

        return chains;
    }


    /// <summary>
    /// Группировка offset-линий (шаги 2c.4 / 2c', AutoDimension.md §2c.4 / §2c') по (направление ×
    /// полоса Δperp ≤ perpThresholdMm × along-gap ≤ gapThresholdMm), опционально ограниченная той же
    /// комнатой через <paramref name="canMergeExtra"/>.
    /// Пороги раздельные: Δperp ≤ RoomOffsetMergeMm (300 мм) сдвигает MergedPerpOffset в середину
    /// между min/max (до 150 мм от каждой грани — для debug приемлемо, refs цепляются к граням),
    /// gap отдельно перепрыгивает разрывы вдоль оси (дверной проём в 2c, колонна в 2c').
    /// Реюз ParallelLineMerger вместо повторной реализации
    /// merge с нуля: даёт along-gap через AlongConnected (без него собственноручный merge мог бы
    /// объединить несмежные сегменты одной комнаты, напр. разные плечи П-образной комнаты через нишу)
    /// и объединение параллельных линий по середине между их перпендикулярными проекциями.
    /// Противоположные стороны комнаты не сливаются: ParallelLineMerger.CanMerge отсекает сегменты
    /// с противонаправленным Perpendicular.
    /// Rooms результирующей линии — объединение (без дублей по Id) комнат всех вошедших групп,
    /// не только первой — иначе шаг 2c' (canMergeExtra=null, cross-room) терял бы соседние
    /// помещения, слитые в общую цепочку.
    /// </summary>
    private static List<RoomLine> MergeLines(List<RoomLine> lines, double perpThresholdMm, double gapThresholdMm, Func<MergeableLineSegment<RoomLine>, MergeableLineSegment<RoomLine>, bool>? canMergeExtra)
    {
        if (lines.Count == 0)
        {
            return [];
        }

        List<MergeableLineSegment<RoomLine>> mergeable = [.. lines.Select(line => ParallelLineMerger.CreateSegment(BuildOffsetLine(line), line.InwardNormal, line))];

        List<MergedLineGroup<RoomLine>> groups = ParallelLineMerger.Merge(
            mergeable,
            perpThresholdMm,
            gapThresholdMm,
            canMergeExtra);

        return [.. groups.Select(group => new RoomLine(
            group.Direction,
            group.Perpendicular,
            group.MergedPerpOffset,
            group.AlongMin,
            group.AlongMax,
            [.. group.Payloads.SelectMany(static payload => payload.Segments)],
            MergeRooms(group.Payloads)))];
    }


    private static List<Room> MergeRooms(IReadOnlyList<RoomLine> payloads) => [.. payloads.SelectMany(static payload => payload.Rooms).GroupBy(static room => room.Id).Select(static group => group.First())];


    /// <summary>
    /// Шаг 2c.5 (AutoDimension.md §2c.5): растягивает каждую линию на extensionMm с обоих концов вдоль Direction.
    /// </summary>
    private static List<RoomLine> ExtendAlong(List<RoomLine> lines, double extensionMm)
    {
        double extension = UnitManager.MmToFoot(extensionMm);

        return [.. lines.Select(line => line with
        {
            AlongMin = line.AlongMin - extension,
            AlongMax = line.AlongMax + extension,
        })];
    }


    private static Line BuildOffsetLine(RoomLine line) =>
        CanonicalLineBuilder.Build(
            line.Direction,
            line.InwardNormal,
            line.AlongMin,
            line.AlongMax,
            line.MergedPerpOffset);


    // Шаги 2c.1–2c.3 (AutoDimension.md §2c.1–2c.3): inward-нормаль, отступ по таблице, построение RoomLine.
    private static bool TryBuildMergedOffsetLine(RoomBoundarySegment boundary, ILogger? logger, out RoomLine chain)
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
            DimensionThresholds.RoomInteriorStepMm,
            DimensionThresholds.RoomPolygonProbeMm);

        double roomAreaM2 = UnitManager.FootSqToMeterSq(boundary.Room.Area);
        double faceLengthMm = UnitManager.FootToMm(finish.Length);
        double offsetMm = DimensionThresholds.ResolveRoomOffsetMm(roomAreaM2, faceLengthMm);
        double offsetDistance = UnitManager.MmToFoot(offsetMm);

        XYZ direction = VectorHelper.CanonicalGridDirection(delta);
        XYZ mid = finish.Evaluate(0.5, true);
        double wallPerpCoord = mid.DotProduct(inwardNormal);
        double perpOffset = wallPerpCoord + offsetDistance;

        double alongStart = start.DotProduct(direction);
        double alongEnd = end.DotProduct(direction);
        double alongMin = Math.Min(alongStart, alongEnd);
        double alongMax = Math.Max(alongStart, alongEnd);

        chain = new RoomLine(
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
