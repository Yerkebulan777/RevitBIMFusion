using GeometryUtils;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryPlanProbe
{
    internal readonly record struct ProbeSquare(TopologyPoint Center, TopologyPoint SegmentDirection);

    internal readonly record struct WallAxis(TopologyPoint Start, TopologyPoint End);

    // Ориентация и дистанция до оси. Пересечение квадрата с хостом — PlanSectionOutline на виде.
    internal static bool TryWallDistance(ProbeSquare probe, WallAxis wall, out double distance)
    {
        distance = double.PositiveInfinity;
        TopologyPoint wallDelta = wall.End - wall.Start;
        double wallLength = wallDelta.Length;
        if (wallLength <= 1e-9)
        {
            return false;
        }

        TopologyPoint wallDirection = wallDelta * (1.0 / wallLength);
        if (!PlanHostObstaclePolicy.IncludesWall(probe.SegmentDirection, wallDirection))
        {
            return false;
        }

        double along = Math.Max(0, Math.Min((probe.Center - wall.Start).Dot(wallDirection), wallLength));
        distance = (probe.Center - (wall.Start + (wallDirection * along))).Length;
        return true;
    }
}
