using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Offset finish-линий внутрь помещения: inward-нормаль + отступ по таблице. Работает по сырым
/// (категориально отфильтрованным, ещё не смерженным) сегментам — merge происходит позже, на офсетнутых
/// линиях (RoomLineMerger.MergeOffsetLines, шаг после offset), т.к. offset считается по своей комнате каждой грани.</summary>
public static class RoomOffsetLineBuilder
{
    /// <summary>Пайплайн offset-линий: каждый сырой (один элемент, своя комната) сегмент → одна RoomLine.</summary>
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

        XYZ roomSideNormal = GeometryHelper.ResolveRoomSideNormal(
            finish, boundary.Room, logger,
            DimensionThresholds.RoomInteriorStepMm,
            DimensionThresholds.RoomPolygonProbeMm);

        double roomAreaM2 = UnitManager.FootSqToMeterSq(boundary.Room.Area);
        double faceLengthMm = UnitManager.FootToMm(finish.Length);

        XYZ direction = VectorHelper.CanonicalGridDirection(delta);

        // ResolveRoomSideNormal возвращает перпендикуляр к РЕБРУ полигона комнаты, а ребро подбирается
        // с допуском 0.985 (≈10°) — эта нормаль не ортогональна оси самой грани. От неё берём только
        // знак («внутрь»), сам вектор строим как rot90 своей оси. Пара (direction, inwardNormal)
        // обязана быть ортонормированной: на ней держатся и merge (ParallelLineMerger, предусловие
        // класса), и построение линии (CanonicalLineBuilder).
        XYZ inwardNormal = new(-direction.Y, direction.X, 0);

        if (inwardNormal.DotProduct(roomSideNormal) < 0)
        {
            inwardNormal = inwardNormal.Negate();
        }

        double perpOffset = ResolveOffsetPerpCoord(finish.Evaluate(0.5, true), inwardNormal, roomAreaM2, faceLengthMm);

        double alongStart = start.DotProduct(direction);
        double alongEnd = end.DotProduct(direction);
        double alongMin = Math.Min(alongStart, alongEnd);
        double alongMax = Math.Max(alongStart, alongEnd);

        var dominant = new BoundarySegmentRef(boundary.Room, boundary.BoundaryElementId, finish);

        chain = new RoomLine(direction, inwardNormal, perpOffset, alongMin, alongMax, [dominant], boundary.Rooms, dominant);

        return true;
    }

    /// <summary>perpOffset = проекция midpoint finish-грани на inward-нормаль + отступ по таблице (шаг 8.2:
    /// база по стороне грани + одна else-if поправка площадь/длина, вся таблица — DimensionThresholds.ResolveRoomOffsetMm).
    /// Общая формула для сырой грани (Build) и для пересчёта offset смерженной группы (RoomLineMerger, шаг 9.2).</summary>
    internal static double ResolveOffsetPerpCoord(XYZ finishMid, XYZ inwardNormal, double roomAreaM2, double faceLengthMm)
    {
        double offsetMm = DimensionThresholds.ResolveRoomOffsetMm(roomAreaM2, faceLengthMm, inwardNormal.X, inwardNormal.Y, out _);

        return finishMid.DotProduct(inwardNormal) + UnitManager.MmToFoot(offsetMm);
    }
}
