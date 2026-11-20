using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryWallProbe
{
    internal readonly record struct ProbeSquare(XYZ Center, XYZ SegmentDirection);

    internal readonly record struct WallAxis(XYZ Start, XYZ End);

    internal static bool TryWallDistance(ProbeSquare probe, WallAxis wall, out double distance)
    {
        distance = double.PositiveInfinity;
        XYZ wallDelta = new(wall.End.X - wall.Start.X, wall.End.Y - wall.Start.Y, 0);
        double wallLength = wallDelta.GetLength();
        if (wallLength <= 1e-9)
        {
            return false;
        }

        XYZ wallDirection = wallDelta * (1.0 / wallLength);
        if (!LineDimensionWitness.IncludesHost(probe.SegmentDirection, wallDirection))
        {
            return false;
        }

        XYZ fromStart = probe.Center - wall.Start;
        double projectedAlong = fromStart.DotProduct(wallDirection);
        double along = Math.Max(0, Math.Min(projectedAlong, wallLength));
        XYZ closest = new(wall.Start.X + (wallDirection.X * along), wall.Start.Y + (wallDirection.Y * along), probe.Center.Z);
        distance = PlanarMath.DistanceXy(probe.Center, closest);
        return true;
    }

    // The search square (RoomSquareMm, PerimeterSquareMm) sees a wall when the wall
    // section overlaps the probe box and an axis is parallel or perpendicular to the
    // probed segment. Returns the nearest axis distance in feet; PositiveInfinity
    // when the square sees no wall.
    internal static double SeenWallDistanceFt(ProbeSquare probe, Outline probeBox, Outline section, IReadOnlyList<WallAxis> walls)
    {
        if (!section.Intersects(probeBox, 0))
        {
            return double.PositiveInfinity;
        }

        return walls
            .Select(wall => TryWallDistance(probe, wall, out double distance) ? distance : double.PositiveInfinity)
            .DefaultIfEmpty(double.PositiveInfinity)
            .Min();
    }
}
