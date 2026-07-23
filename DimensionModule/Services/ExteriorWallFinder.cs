using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Находит стены наружного периметра: параллельная стена периметрная, если в направлении
/// её <see cref="Wall.Orientation"/> нет другой стены с перекрывающимся span, расположенной дальше наружу.</summary>
public static class ExteriorWallFinder
{
    // WHY: совпадает с CollinearGapMm — стыки между колоннами/сегментами фасада не считаются разрывом span.
    private const double SpanGapMm = 200.0;

    private const double OutwardCoordMm = 50.0;

    public static List<Wall> FindPerimeterWalls(IList<Wall> walls, ILogger? logger = null)
    {
        List<WallSegmentInfo> segments = BuildSegmentInfos(walls);

        if (segments.Count == 0)
        {
            logger?.LogInformation("Exterior wall finder: no linear walls");
            return [];
        }

        double spanGap = UnitManager.MmToFoot(SpanGapMm);
        double coordEps = UnitManager.MmToFoot(OutwardCoordMm);

        List<Wall> perimeter = [];

        foreach (WallSegmentInfo self in segments)
        {
            if (IsOutermostExterior(self, segments, spanGap, coordEps))
            {
                perimeter.Add(self.Wall);
            }
        }

        logger?.LogInformation(
            "Exterior walls: {Exterior}/{Total} on perimeter ({Interior} interior filtered out)",
            perimeter.Count,
            segments.Count,
            segments.Count - perimeter.Count);

        return perimeter;
    }

    private static List<WallSegmentInfo> BuildSegmentInfos(IList<Wall> walls)
    {
        List<WallSegmentInfo> segments = [];

        foreach (Wall wall in walls)
        {
            if (wall.Location is not LocationCurve lc || lc.Curve is not Line line)
            {
                continue;
            }

            XYZ orient = wall.Orientation;
            if (orient.IsZeroLength())
            {
                continue;
            }

            orient = orient.Normalize();
            XYZ wallAxis = VectorHelper.CanonicalGridDirection(line.Direction);
            XYZ offset = orient * (wall.Width * 0.5);
            XYZ outerStart = line.GetEndPoint(0) + offset;
            XYZ outerEnd = line.GetEndPoint(1) + offset;
            XYZ outerMid = new XYZ(
                (outerStart.X + outerEnd.X) * 0.5,
                (outerStart.Y + outerEnd.Y) * 0.5,
                (outerStart.Z + outerEnd.Z) * 0.5);

            double along0 = outerStart.DotProduct(wallAxis);
            double along1 = outerEnd.DotProduct(wallAxis);

            segments.Add(new WallSegmentInfo(
                wall,
                orient,
                wallAxis,
                outerMid,
                Math.Min(along0, along1),
                Math.Max(along0, along1)));
        }

        return segments;
    }

    private static bool IsOutermostExterior(WallSegmentInfo self, IReadOnlyList<WallSegmentInfo> all, double spanGapFt, double coordEpsFt)
    {
        double selfOutward = self.OuterMid.DotProduct(self.Orient);

        foreach (WallSegmentInfo other in all)
        {
            if (ReferenceEquals(other.Wall, self.Wall))
            {
                continue;
            }

            if (!VectorHelper.IsParallel(self.WallAxis, other.WallAxis))
            {
                continue;
            }

            double overlap = Math.Min(self.AlongMax, other.AlongMax) - Math.Max(self.AlongMin, other.AlongMin);
            if (overlap <= spanGapFt)
            {
                continue;
            }

            double otherOutward = other.OuterMid.DotProduct(self.Orient);
            if (otherOutward > selfOutward + coordEpsFt)
            {
                return false;
            }
        }

        return true;
    }

    private sealed record WallSegmentInfo(
        Wall Wall,
        XYZ Orient,
        XYZ WallAxis,
        XYZ OuterMid,
        double AlongMin,
        double AlongMax);
}
