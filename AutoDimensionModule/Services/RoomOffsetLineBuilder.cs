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
/// группировка, удлинение → cross-room merge. После merge <see cref="RoomLine.Rooms"/>
/// может содержать несколько помещений.
/// </summary>
public static class RoomOffsetLineBuilder
{
    private static readonly ElementId _structuralColumnCategoryId = new(BuiltInCategory.OST_StructuralColumns);

    /// <summary>Пайплайн offset-линий: per-room → удлинение → cross-room merge.</summary>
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

        // Удлинение per-room-линий перед cross-room merge: запас перекрытия концов через разрыв.
        List<RoomLine> extended = ExtendAlong(perRoom, DimensionThresholds.RoomOffsetLineExtensionMm);

        // Cross-room merge: параллельные offset-линии соседних помещений (общий коридор,
        // разбитый колоннами) объединяются в одну цепочку; gap добирает остаток разрыва.
        List<RoomLine> chains = MergeLines(extended, DimensionThresholds.RoomOffsetMergeMm, DimensionThresholds.RoomCrossMergeGapMm, null);

        if (chains.Count == 0 && boundaries.Count > 0)
        {
            logger?.LogWarning("Offset-цепочки не построены из {BoundaryCount} сегментов", boundaries.Count);
        }

        return chains;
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


    /// <summary>Растягивает каждую линию на extensionMm с обоих концов вдоль Direction.</summary>
    private static List<RoomLine> ExtendAlong(List<RoomLine> lines, double extensionMm)
    {
        double extension = UnitManager.MmToFoot(extensionMm);

        return [.. lines.Select(line => line with
        {
            AlongMin = line.AlongMin - extension,
            AlongMax = line.AlongMax + extension,
        })];
    }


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

        // Отступ: база по стороне грани (правее/ниже — 450, иначе 150) + поправки
        // ступени по площади и по длине линии; вся таблица — в DimensionThresholds.ResolveRoomOffsetMm.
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
