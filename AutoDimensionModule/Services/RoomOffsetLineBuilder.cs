using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Offset finish-линий внутрь помещения: inward-нормаль + отступ по таблице. Работает по всем
/// сырым (ещё не смерженным, не отсеянным) сегментам — merge происходит позже, на офсетнутых
/// линиях (RoomLineMerger.MergeOffsetLines), т.к. offset считается по своей комнате каждой грани.</summary>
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
        var canonical = ParallelLineMerger.CreateSegment(finish, roomSideNormal, boundary);

        double roomAreaM2 = UnitManager.FootSqToMeterSq(boundary.Room.Area);
        double faceLengthMm = UnitManager.FootToWholeMm(finish.Length);
        (double perpOffset, double offsetMm) = ResolveOffsetPerpCoord(
            finish.Evaluate(0.5, true), canonical.Perpendicular, roomAreaM2, faceLengthMm);

        var dominant = new BoundarySegmentRef(boundary.Room, boundary.BoundaryElementId, finish);

        chain = new RoomLine(
            canonical.Direction, canonical.Perpendicular, perpOffset, offsetMm, canonical.AlongMin, canonical.AlongMax,
            boundary.Weight, [dominant], [boundary.Room], dominant);

        return true;
    }

    /// <summary>perpOffset = проекция midpoint finish-грани на inward-нормаль + отступ по таблице:
    /// база по стороне грани + независимые if-поправки площадь/длина, вся таблица — DimensionThresholds.ResolveRoomOffsetMm).
    /// Общая формула для сырой грани (Build) и для пересчёта offset смерженной группы (RoomLineMerger).
    /// Возвращает кортеж: perpOffset (фут, абсолютная координата для RoomLine.MergedPerpOffset/ResolveGroupPerpOffset)
    /// и offsetMm (мм, значение таблицы — сохраняется в RoomLine.OffsetMm для будущей правки merge).</summary>
    internal static (double PerpOffset, double OffsetMm) ResolveOffsetPerpCoord(XYZ finishMid, XYZ inwardNormal, double roomAreaM2, double faceLengthMm)
    {
        double offsetMm = DimensionThresholds.ResolveRoomOffsetMm(roomAreaM2, faceLengthMm, inwardNormal.X, inwardNormal.Y);

        return (finishMid.DotProduct(inwardNormal) + UnitManager.MmToFoot(offsetMm), offsetMm);
    }
}
