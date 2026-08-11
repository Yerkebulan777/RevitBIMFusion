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

        TopologyPoint start = TopologyXyz.ToTopologyPoint(finish.GetEndPoint(0));
        TopologyPoint end = TopologyXyz.ToTopologyPoint(finish.GetEndPoint(1));
        TopologyPoint hint = TopologyXyz.ToTopologyPoint(roomSideNormal);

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

        double roomAreaM2 = UnitManager.FootSqToMeterSq(boundary.Room.Area);
        double faceLengthMm = UnitManager.FootToWholeMm(finish.ApproximateLength);
        (double perpOffset, _) = ResolveOffsetPerpCoord(
            finish.Evaluate(0.5, true), TopologyXyz.ToXyz(perpendicular), roomAreaM2, faceLengthMm);

        line = new RoomLine(
            direction,
            perpendicular,
            Math.Min(alongStart, alongEnd),
            Math.Max(alongStart, alongEnd),
            perpOffset,
            [boundary]);

        return true;
    }

    internal static (double PerpOffset, double OffsetMm) ResolveOffsetPerpCoord(XYZ finishMid, XYZ inwardNormal, double roomAreaM2, double faceLengthMm)
    {
        double offsetMm = DimensionThresholds.ResolveRoomOffsetMm(roomAreaM2, faceLengthMm, inwardNormal.X, inwardNormal.Y);

        return (finishMid.DotProduct(inwardNormal) + UnitManager.MmToFoot(offsetMm), offsetMm);
    }
}
