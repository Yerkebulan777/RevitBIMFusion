using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryPlanProbe
{
    internal readonly record struct ProbeSquare(XYZ Center, XYZ SegmentDirection);

    internal readonly record struct WallAxis(XYZ Start, XYZ End);

    // Ориентация и дистанция до оси. Пересечение квадрата с хостом — Outline.Intersects на виде.
    internal static bool TryWallDistance(ProbeSquare probe, WallAxis wall, out double distance)
    {
        distance = double.PositiveInfinity;
        XYZ wallDelta = wall.End - wall.Start;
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
        XYZ closest = wall.Start + (wallDirection * along);
        double dx = probe.Center.X - closest.X;
        double dy = probe.Center.Y - closest.Y;
        distance = Math.Sqrt((dx * dx) + (dy * dy));
        return true;
    }
}
