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
    // Finish-линия на каждый сырой сегмент: inward-нормаль и оси без табличного сдвига.
    public static List<RoomLine> Build(IReadOnlyList<RoomBoundarySegment> boundaries, ILogger? logger = null)
    {
        var built = new List<RoomLine>(boundaries.Count);

        foreach (RoomBoundarySegment boundary in boundaries)
        {
            if (TryBuildFinishLine(boundary, logger, out RoomLine? line))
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

    // Табличный inward-offset после merge: площадь — max среди Rooms, длина — всей линии.
    public static List<RoomLine> ApplyOffset(IReadOnlyList<RoomLine> lines)
    {
        var offset = new List<RoomLine>(lines.Count);

        foreach (RoomLine line in lines)
        {
            double roomAreaM2 = MaxRoomAreaM2(line.Rooms);
            double lengthMm = UnitManager.FootToWholeMm(line.AlongMax - line.AlongMin);
            XYZ normal = TopologyXyz.ToXyz(line.Perpendicular);
            double offsetMm = DimensionThresholds.ResolveRoomOffsetMm(roomAreaM2, lengthMm, normal.X, normal.Y);
            offset.Add(line with { PerpOffset = line.PerpOffset + UnitManager.MmToFoot(offsetMm) });
        }

        return offset;
    }

    private static bool TryBuildFinishLine(RoomBoundarySegment boundary, ILogger? logger, out RoomLine line)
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

        var start = TopologyXyz.ToTopologyPoint(finish.GetEndPoint(0));
        var end = TopologyXyz.ToTopologyPoint(finish.GetEndPoint(1));
        var hint = TopologyXyz.ToTopologyPoint(roomSideNormal);

        TopologyPoint direction = (end - start).Normalize();
        if (direction.X < -1e-9 || (Math.Abs(direction.X) < 1e-9 && direction.Y < 0))
        {
            direction = direction.Negate();
        }

        var perpendicular = new TopologyPoint(-direction.Y, direction.X);
        if (hint.Dot(perpendicular) < 0)
        {
            perpendicular = perpendicular.Negate();
        }

        double alongStart = start.Dot(direction);
        double alongEnd = end.Dot(direction);
        XYZ mid = finish.Evaluate(0.5, true);
        double perpOffset = mid.DotProduct(TopologyXyz.ToXyz(perpendicular));

        line = new RoomLine(
            direction,
            perpendicular,
            Math.Min(alongStart, alongEnd),
            Math.Max(alongStart, alongEnd),
            perpOffset,
            [boundary]);

        return true;
    }

    private static double MaxRoomAreaM2(IReadOnlyList<Room> rooms)
    {
        double maxArea = rooms[0].Area;

        for (int index = 1; index < rooms.Count; index++)
        {
            if (rooms[index].Area > maxArea)
            {
                maxArea = rooms[index].Area;
            }
        }

        return UnitManager.FootSqToMeterSq(maxArea);
    }
}
