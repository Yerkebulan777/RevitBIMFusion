using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomOffsetLineBuilder
{
    public static List<RoomLine> Build(IReadOnlyList<RoomBoundarySegment> boundaries, ILogger? logger = null)
    {
        var built = new List<RoomLine>(boundaries.Count);

        foreach (RoomBoundarySegment boundary in boundaries)
        {
            if (TryBuildOffsetLine(boundary, logger, out RoomLine? line))
            {
                built.Add(line);
            }
        }

        if (built.Count == 0 && boundaries.Count > 0)
        {
            logger?.LogWarning("room-линии: не построены из {BoundaryCount} сегментов", boundaries.Count);
        }

        return built;
    }


    // Inward-нормаль, отступ по таблице, построение RoomLine.
    private static bool TryBuildOffsetLine(RoomBoundarySegment boundary, ILogger? logger, out RoomLine line)
    {
        line = null!;

        Line finish = boundary.Segment;

        if ((finish.GetEndPoint(1) - finish.GetEndPoint(0)).IsZeroLength())
        {
            return false;
        }

        XYZ roomSideNormal = GeometryHelper.ResolveRoomSideNormal(
            finish, boundary.Room, logger,
            DimensionThresholds.RoomInteriorStepMm,
            DimensionThresholds.RoomPolygonProbeMm);

        // ResolveRoomSideNormal возвращает перпендикуляр к РЕБРУ полигона комнаты, а ребро подбирается
        // с допуском 0.985 (≈10°) — эта нормаль не ортогональна оси самой грани. CreateSegment уже
        // строит ортонормированную пару (rot90 своей оси, знак — от hint) для ровно этого случая —
        // переиспользуем её, а не собираем ту же формулу второй раз. Пара (Direction, Perpendicular)
        // обязана быть ортонормированной: на ней держатся и merge (ParallelLineMerger, предусловие
        // класса), и построение линии (CanonicalLineBuilder).
        TopologyPoint start = TopologyXyz.ToTopologyPoint(finish.GetEndPoint(0));
        TopologyPoint end = TopologyXyz.ToTopologyPoint(finish.GetEndPoint(1));
        TopologyPoint hint = TopologyXyz.ToTopologyPoint(roomSideNormal);

        // Payload временный — OffsetMm пересчитывается ниже вместе с perpOffset, ссылка на boundary
        // нужна тут только чтобы удовлетворить non-null payload у CreateSegment.
        var placeholderPayload = new RoomPayload(0, boundary.Weight, [boundary], [boundary.Room], boundary);

        MergedLine<RoomPayload> canonical = GeometryUtils.ParallelLineMerger.CreateSegment(start, end, hint, placeholderPayload);

        double roomAreaM2 = UnitManager.FootSqToMeterSq(boundary.Room.Area);
        double faceLengthMm = UnitManager.FootToWholeMm(finish.Length);
        (double perpOffset, double offsetMm) = ResolveOffsetPerpCoord(
            finish.Evaluate(0.5, true), TopologyXyz.ToXyz(canonical.Perpendicular), roomAreaM2, faceLengthMm);

        // CreateSegment.PerpOffset — это mid·perp самой грани (координата ребра как есть); нам нужна
        // координата линии РАЗМЕРА — грань, отодвинутая внутрь на табличный отступ (ResolveRoomOffsetMm,
        // зависит от площади/длины комнаты). Табличное значение подменяет геометрическое явно, а не
        // складывается с ним — иначе задвоили бы уже учтённый в hint отступ.
        var payload = placeholderPayload with { OffsetMm = offsetMm };

        line = new RoomLine(
            canonical.Direction,
            canonical.Perpendicular,
            canonical.AlongMin,
            canonical.AlongMax,
            perpOffset,
            [payload]);

        return true;
    }

    internal static (double PerpOffset, double OffsetMm) ResolveOffsetPerpCoord(XYZ finishMid, XYZ inwardNormal, double roomAreaM2, double faceLengthMm)
    {
        double offsetMm = DimensionThresholds.ResolveRoomOffsetMm(roomAreaM2, faceLengthMm, inwardNormal.X, inwardNormal.Y);

        return (finishMid.DotProduct(inwardNormal) + UnitManager.MmToFoot(offsetMm), offsetMm);
    }
}
