using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace AutoDimensionModule.Services;

/// <summary>
/// Offset finish-линий внутрь помещения: inward-нормаль, отступ по таблице, per-room линия,
/// группировка → cross-room merge. После merge <see cref="RoomLine.Rooms"/>
/// может содержать несколько помещений.
/// </summary>
public static class RoomOffsetLineBuilder
{
    private static readonly ElementId _structuralColumnCategoryId = new(BuiltInCategory.OST_StructuralColumns);

    /// <summary>Пайплайн offset-линий: per-room → cross-room merge.</summary>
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

        // После 1-го (per-room) мержа: линии, целиком собранные из границ несущих колонн или
        // стен группы модели «Временные конструкции», размерной информации не несут — не рисуем.
        var elementCache = new Dictionary<ElementId, Element?>();
        perRoom = [.. perRoom.Where(line => !IsNonDimensionableLine(line, elementCache))];

        // Cross-room merge: параллельные offset-линии соседних помещений (общий коридор,
        // разбитый колоннами) объединяются в одну цепочку. Gap ступенчатый по длине большей
        // линии пары, поэтому Merge получает верхнюю границу шкалы, а ступень проверяет предикат.
        // Проход повторяется, пока слияния идут: выросшая цепочка попадает на следующую ступень
        // и открывает больший gap для соседа, которого прошлый проход не дотянул.
        List<RoomLine> chains = perRoom;
        int previousCount;

        do
        {
            previousCount = chains.Count;
            chains = MergeLines(chains, DimensionThresholds.RoomOffsetMergeMm, DimensionThresholds.RoomCrossMergeGapVeryLongMm, CanMergeCrossRoom);
        }
        while (chains.Count < previousCount);

        if (chains.Count == 0 && boundaries.Count > 0)
        {
            logger?.LogWarning("Offset-цепочки не построены из {BoundaryCount} сегментов", boundaries.Count);
        }

        return chains;
    }


    /// <summary>
    /// Ступень gap для cross-room merge (2c'): реальный разрыв вдоль оси ≤ порога, взятого по длине
    /// большей из пары линий. <see cref="ParallelLineMerger.Merge"/> вызывается с верхней границей
    /// шкалы, поэтому саму ступень проверяет этот предикат.
    /// </summary>
    private static bool CanMergeCrossRoom(MergeableLineSegment<RoomLine> left, MergeableLineSegment<RoomLine> right)
    {
        double gap = Math.Max(0, Math.Max(left.AlongMin, right.AlongMin) - Math.Min(left.AlongMax, right.AlongMax));
        double longestMm = UnitManager.FootToMm(Math.Max(left.AlongMax - left.AlongMin, right.AlongMax - right.AlongMin));

        return UnitManager.FootToMm(gap) <= DimensionThresholds.ResolveCrossMergeGapMm(longestMm);
    }


    /// <summary>
    /// Группировка offset-линий по (направление × полоса Δperp ≤ <paramref name="perpThresholdMm"/> ×
    /// along-gap ≤ <paramref name="gapThresholdMm"/>), опционально ограниченная одной комнатой
    /// через <paramref name="canMergeExtra"/>.
    /// Переиспользует <see cref="ParallelLineMerger"/>: AlongConnected не даёт слиться несмежным
    /// сегментам, противоположные стороны отсекаются по противонаправленному Perpendicular.
    /// Rooms результата — объединение комнат всех групп.
    /// </summary>
    private static List<RoomLine> MergeLines(List<RoomLine> lines, double perpThresholdMm, double gapThresholdMm, Func<MergeableLineSegment<RoomLine>, MergeableLineSegment<RoomLine>, bool>? canMergeExtra)
    {
        List<MergeableLineSegment<RoomLine>> mergeable = [.. lines.Select(line => ParallelLineMerger.CreateSegment(BuildOffsetLine(line), line.InwardNormal, line))];

        List<MergedLineGroup<RoomLine>> groups = ParallelLineMerger.Merge(mergeable, perpThresholdMm, gapThresholdMm, canMergeExtra);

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
    /// Все исходные сегменты — несущие колонны (<c>OST_StructuralColumns</c>) или стены группы модели
    /// «Временные конструкции» — линия размерной информации не несёт (2c.4').
    /// </summary>
    private static bool IsNonDimensionableLine(RoomLine line, Dictionary<ElementId, Element?> elementCache) =>
        line.Segments.All(segment =>
        {
            Element? element = RoomBoundaryCollector.GetCachedElement(segment.BoundaryElementId, line.Rooms[0].Document, elementCache);

            return element?.Category?.Id == _structuralColumnCategoryId
                || (element is Wall wall && WallModelGroupHelper.IsTemporaryStructureWall(wall));
        });


    private static Line BuildOffsetLine(RoomLine line)
    {
        return CanonicalLineBuilder.Build(line.Direction, line.InwardNormal, line.AlongMin, line.AlongMax, line.MergedPerpOffset);
    }


    // Inward-нормаль, отступ по таблице, построение RoomLine.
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
            finish, boundary.Room, logger,
            DimensionThresholds.RoomInteriorStepMm,
            DimensionThresholds.RoomPolygonProbeMm);

        double roomAreaM2 = UnitManager.FootSqToMeterSq(boundary.Room.Area);
        double faceLengthMm = UnitManager.FootToMm(finish.Length);

        // Отступ: база по стороне грани (правее/ниже — 500, иначе 250) + ровно одна
        // поправка по else-if таблице (площадь или длина линии); вся таблица — в DimensionThresholds.ResolveRoomOffsetMm.
        double offsetMm = DimensionThresholds.ResolveRoomOffsetMm(roomAreaM2, faceLengthMm, inwardNormal.X, inwardNormal.Y, out double baseOffsetMm);
        double offsetDistance = UnitManager.MmToFoot(offsetMm);

        XYZ direction = VectorHelper.CanonicalGridDirection(delta);
        XYZ mid = finish.Evaluate(0.5, true);
        double wallPerpCoord = mid.DotProduct(inwardNormal);
        double perpOffset = wallPerpCoord + offsetDistance;

        logger?.LogDebug(
            "Отступ Room {RoomNumber} ({RoomId}): грань={FaceLengthMm:F0} мм, нормаль=({NormalX:F2}, {NormalY:F2}), " +
            "база={BaseMm:F0} мм, отступ={OffsetMm:F0} мм, perp={PerpMm:F0} мм",
            boundary.Room.Number,
            boundary.Room.Id,
            faceLengthMm,
            inwardNormal.X,
            inwardNormal.Y,
            baseOffsetMm,
            offsetMm,
            UnitManager.FootToMm(perpOffset));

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
