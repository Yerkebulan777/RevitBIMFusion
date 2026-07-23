using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Находит стены наружного периметра: concave hull по наружным углам,
/// затем отсев изолированных сегментов — оба конца дальше 3 м от концов других периметрных стен.</summary>
public static class ExteriorWallFinder
{
    private const double EdgeMatchMm = 500.0;
    private const double CornerMergeMm = 100.0;
    private const double MaxEndpointGapMm = 3000.0;


    public static List<Wall> FindPerimeterWalls(IList<Wall> walls, ILogger? logger = null)
    {
        List<WallSegment> linear = [];

        foreach (Wall wall in walls)
        {
            if (wall.Location is not LocationCurve lc || lc.Curve is not Line wl)
            {
                continue;
            }

            XYZ orient = wall.Orientation;
            if (orient.IsZeroLength())
            {
                continue;
            }

            XYZ offset = orient * (wall.Width * 0.5);
            linear.Add(new WallSegment(
                wall,
                wl.GetEndPoint(0) + offset,
                wl.GetEndPoint(1) + offset));
        }

        if (linear.Count == 0)
        {
            logger?.LogInformation("Exterior wall finder: no linear walls");
            return [];
        }

        double mergeTolerance = UnitManager.MmToFoot(CornerMergeMm);
        double edgeTolerance = UnitManager.MmToFoot(EdgeMatchMm);
        double maxEndpointGap = UnitManager.MmToFoot(MaxEndpointGapMm);

        var corners = new List<XYZ>(linear.Count * 2);
        foreach (WallSegment segment in linear)
        {
            corners.Add(segment.OuterStart);
            corners.Add(segment.OuterEnd);
        }

        List<XYZ> hull = ConcaveHullHelper.Build2D(corners, mergeTolerance);
        List<WallSegment> onBoundary = [];

        if (hull.Count < 3)
        {
            onBoundary.AddRange(linear);
        }
        else
        {
            foreach (WallSegment segment in linear)
            {
                if (ConcaveHullHelper.SegmentOnBoundary2D(segment.OuterStart, segment.OuterEnd, hull, edgeTolerance))
                {
                    onBoundary.Add(segment);
                }
            }
        }

        List<WallSegment> connected = FilterConnectedSegments(onBoundary, maxEndpointGap);
        List<Wall> perimeter = connected.ConvertAll(segment => segment.Wall);

        logger?.LogInformation(
            "Exterior walls: {Exterior}/{Total} on perimeter ({Interior} interior filtered out), hull vertices {HullVertices}, on boundary {Boundary}, after connectivity {Connected}",
            perimeter.Count,
            linear.Count,
            linear.Count - perimeter.Count,
            hull.Count,
            onBoundary.Count,
            connected.Count);

        return perimeter;
    }

    /// <summary>Оставляет стены, у которых хотя бы один наружный угол в пределах gap от угла другой граничной стены.</summary>
    private static List<WallSegment> FilterConnectedSegments(IReadOnlyList<WallSegment> onBoundary, double maxGapFt)
    {
        if (onBoundary.Count <= 1)
        {
            return [.. onBoundary];
        }

        var connected = new List<WallSegment>(onBoundary.Count);

        foreach (WallSegment segment in onBoundary)
        {
            if (IsEndpointNearOtherWall(segment.OuterStart, segment.Wall.Id, onBoundary, maxGapFt) ||
                IsEndpointNearOtherWall(segment.OuterEnd, segment.Wall.Id, onBoundary, maxGapFt))
            {
                connected.Add(segment);
            }
        }

        return connected;
    }

    private static bool IsEndpointNearOtherWall(XYZ point, ElementId selfId, IReadOnlyList<WallSegment> onBoundary, double maxGapFt)
    {
        foreach (WallSegment other in onBoundary)
        {
            if (other.Wall.Id == selfId)
            {
                continue;
            }

            if (Distance2D(point, other.OuterStart) <= maxGapFt ||
                Distance2D(point, other.OuterEnd) <= maxGapFt)
            {
                return true;
            }
        }

        return false;
    }

    private static double Distance2D(XYZ first, XYZ second)
    {
        double dx = first.X - second.X;
        double dy = first.Y - second.Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    private sealed record WallSegment(Wall Wall, XYZ OuterStart, XYZ OuterEnd);
}
