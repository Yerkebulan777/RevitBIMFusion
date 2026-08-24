using GeometryUtils;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryPlanProbe
{
    private const double OrientationTolerance = 1e-9;

    // Квадрат axis-aligned в мировых XY; SegmentDirection задаёт только допустимую ориентацию стены.
    internal readonly record struct ProbeSquare(TopologyPoint Center, TopologyPoint SegmentDirection, double HalfSize);

    internal readonly record struct WallAxis(TopologyPoint Start, TopologyPoint End, double HalfWidth);

    internal static bool TryWallDistance(ProbeSquare probe, WallAxis wall, out double distance)
    {
        distance = double.PositiveInfinity;
        TopologyPoint segmentDirection = probe.SegmentDirection.Normalize();
        TopologyPoint wallDelta = wall.End - wall.Start;
        double wallLength = wallDelta.Length;
        if (segmentDirection.Length <= 1e-9 || wallLength <= 1e-9)
        {
            return false;
        }

        TopologyPoint wallDirection = wallDelta * (1.0 / wallLength);
        if (!SegmentMergePredicate.AreParallel(segmentDirection, wallDirection, OrientationTolerance)
            && Math.Abs(segmentDirection.Dot(wallDirection)) >= OrientationTolerance)
        {
            return false;
        }

        TopologyPoint fromStart = probe.Center - wall.Start;
        double along = fromStart.Dot(wallDirection);
        double squareAlongReach = probe.HalfSize * (Math.Abs(wallDirection.X) + Math.Abs(wallDirection.Y));
        if (!PlanarMath.IsWithinSegmentBand(along, wallLength, squareAlongReach))
        {
            return false;
        }

        var wallNormal = new TopologyPoint(-wallDirection.Y, wallDirection.X);
        distance = Math.Abs(fromStart.Dot(wallNormal));
        double squarePerpendicularReach = probe.HalfSize * (Math.Abs(wallNormal.X) + Math.Abs(wallNormal.Y));
        return distance <= wall.HalfWidth + squarePerpendicularReach;
    }
}