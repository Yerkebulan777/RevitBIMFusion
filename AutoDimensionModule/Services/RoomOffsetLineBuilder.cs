using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Offset finish-линий внутрь помещения: inward-нормаль + отступ по таблице. Merge — единый, до фильтра (шаг 6.6).</summary>
public static class RoomOffsetLineBuilder
{
    /// <summary>Пайплайн offset-линий: каждый отфильтрованный merged-сегмент → одна RoomLine (без повторного merge).</summary>
    public static List<RoomLine> Build(IReadOnlyList<RoomBoundarySegment> boundaries, ILogger? logger = null)
    {
        var built = new List<RoomLine>(boundaries.Count);

        foreach (RoomBoundarySegment boundary in boundaries)
        {
            if (TryBuildOffsetLine(boundary, logger, out RoomLine? chain))
            {
                built.Add(chain);
            }
        }

        if (built.Count == 0 && boundaries.Count > 0)
        {
            logger?.LogWarning("room-линии: цепочки не построены из {BoundaryCount} сегментов", boundaries.Count);
        }

        return built;
    }


    // Inward-нормаль, отступ по таблице, построение RoomLine.
    private static bool TryBuildOffsetLine(RoomBoundarySegment boundary, ILogger? logger, out RoomLine chain)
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
        double offsetMm = DimensionThresholds.ResolveRoomOffsetMm(roomAreaM2, faceLengthMm, inwardNormal.X, inwardNormal.Y, out _);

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
            boundary.Rooms);

        return true;
    }


}
