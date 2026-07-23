using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Находит стены наружного периметра: локальный outermost overlap + восстановление
/// re-entrant/ступенчатых участков через concave hull по первичным кандидатам.</summary>
public static class ExteriorWallFinder
{
    // WHY: совпадает с CollinearGapMm — стыки между колоннами/сегментами фасада не считаются разрывом span.
    private const double SpanGapMm = 200.0;

    private const double OutwardCoordMm = 50.0;

    private const double CornerMergeMm = 150.0;

    // WHY: пробная точка за наружной гранью — чуть больше половины типовой толщины стены.
    private const double OutwardProbeMm = 300.0;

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
        double mergeTolerance = UnitManager.MmToFoot(CornerMergeMm);
        double probeDistance = UnitManager.MmToFoot(OutwardProbeMm);

        List<WallSegmentInfo> primary = [];
        foreach (WallSegmentInfo self in segments)
        {
            if (IsOutermostExterior(self, segments, spanGap, coordEps))
            {
                primary.Add(self);
            }
        }

        int recovered = 0;
        List<Wall> perimeter = [];
        var primaryIds = new HashSet<ElementId>(primary.Select(p => p.Wall.Id));

        if (primary.Count == 0)
        {
            foreach (WallSegmentInfo self in segments)
            {
                perimeter.Add(self.Wall);
            }
        }
        else if (primary.Count == segments.Count)
        {
            foreach (WallSegmentInfo self in primary)
            {
                perimeter.Add(self.Wall);
            }
        }
        else
        {
            List<XYZ> hullCorners = new List<XYZ>(primary.Count * 2);
            foreach (WallSegmentInfo info in primary)
            {
                hullCorners.Add(info.OuterStart);
                hullCorners.Add(info.OuterEnd);
            }

            List<XYZ> hull = ConcaveHullHelper.Build2D(hullCorners, mergeTolerance);

            foreach (WallSegmentInfo self in segments)
            {
                if (primaryIds.Contains(self.Wall.Id))
                {
                    perimeter.Add(self.Wall);
                    continue;
                }

                if (hull.Count >= 3 &&
                    ConcaveHullHelper.IsOutwardFacing2D(self.OuterMid, self.Orient, hull, probeDistance))
                {
                    perimeter.Add(self.Wall);
                    recovered++;
                }
            }
        }

        logger?.LogInformation(
            "Exterior walls: {Exterior}/{Total} on perimeter ({Interior} interior filtered out, {Recovered} recovered by hull)",
            perimeter.Count,
            segments.Count,
            segments.Count - perimeter.Count,
            recovered);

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
                outerStart,
                outerEnd,
                outerMid,
                Math.Min(along0, along1),
                Math.Max(along0, along1)));
        }

        return segments;
    }

    private static bool IsOutermostExterior(
        WallSegmentInfo self,
        IReadOnlyList<WallSegmentInfo> all,
        double spanGapFt,
        double coordEpsFt)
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

            // WHY: стены на противоположных сторонах L-угла смотрят навстречу — не конкурируют за «наружность».
            if (other.Orient.DotProduct(self.Orient) <= 0)
            {
                continue;
            }

            double overlap = Math.Min(self.AlongMax, other.AlongMax) - Math.Max(self.AlongMin, other.AlongMin);
            if (overlap <= spanGapFt)
            {
                continue;
            }

            double otherOutward = other.OuterMid.DotProduct(self.Orient);
            if (otherOutward <= selfOutward + coordEpsFt)
            {
                continue;
            }

            XYZ toOther = other.OuterMid - self.OuterMid;
            if (toOther.IsZeroLength() || !VectorHelper.IsParallel(toOther, self.Orient))
            {
                // WHY: параллельная стена «с другого конца» здания не должна гасить re-entrant участок.
                continue;
            }

            return false;
        }

        return true;
    }

    private sealed record WallSegmentInfo(
        Wall Wall,
        XYZ Orient,
        XYZ WallAxis,
        XYZ OuterStart,
        XYZ OuterEnd,
        XYZ OuterMid,
        double AlongMin,
        double AlongMax);
}
