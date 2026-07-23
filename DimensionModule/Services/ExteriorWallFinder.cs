using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Находит стены наружного периметра: крайние полосы по каждому направлению оси,
/// затем concave hull по их углам и восстановление ступенек/re-entrant по ребру hull.</summary>
public static class ExteriorWallFinder
{
    private const double BandGapMm = 200.0;

    private const double CornerMergeMm = 150.0;

    private const double EdgeMatchMm = 200.0;

    public static List<Wall> FindPerimeterWalls(IList<Wall> walls, ILogger? logger = null)
    {
        XYZ centroid = ComputeBuildingCentroid(walls);
        List<WallSegmentInfo> segments = BuildSegmentInfos(walls, centroid);

        if (segments.Count == 0)
        {
            logger?.LogInformation("Exterior wall finder: no linear walls");
            return [];
        }

        double bandGap = UnitManager.MmToFoot(BandGapMm);
        double mergeTolerance = UnitManager.MmToFoot(CornerMergeMm);
        double edgeTolerance = UnitManager.MmToFoot(EdgeMatchMm);

        var primaryIds = new HashSet<ElementId>();

        foreach (IGrouping<BandAxisKey, WallSegmentInfo> axisGroup in segments.GroupBy(s => s.AxisKey))
        {
            double minOffset = axisGroup.Min(s => s.PerpOffset);
            double maxOffset = axisGroup.Max(s => s.PerpOffset);

            foreach (WallSegmentInfo info in axisGroup)
            {
                if (info.PerpOffset <= minOffset + bandGap || info.PerpOffset >= maxOffset - bandGap)
                {
                    primaryIds.Add(info.Wall.Id);
                }
            }
        }

        int recovered = 0;
        var perimeter = new List<Wall>();
        var seen = new HashSet<ElementId>();
        List<XYZ> hull = [];

        if (primaryIds.Count > 0 && primaryIds.Count < segments.Count)
        {
            List<XYZ> hullCorners = new List<XYZ>(primaryIds.Count * 2);
            foreach (WallSegmentInfo info in segments)
            {
                if (primaryIds.Contains(info.Wall.Id))
                {
                    hullCorners.Add(info.OuterStart);
                    hullCorners.Add(info.OuterEnd);
                }
            }

            hull = ConcaveHullHelper.Build2D(hullCorners, mergeTolerance);
        }

        foreach (WallSegmentInfo info in segments)
        {
            if (!seen.Add(info.Wall.Id))
            {
                continue;
            }

            if (primaryIds.Contains(info.Wall.Id))
            {
                perimeter.Add(info.Wall);
                continue;
            }

            if (hull.Count >= 3 &&
                ConcaveHullHelper.SegmentOnBoundary2D(info.OuterStart, info.OuterEnd, hull, edgeTolerance) &&
                !ConcaveHullHelper.ContainsPointStrictlyInside2D(info.OuterMid, hull))
            {
                perimeter.Add(info.Wall);
                recovered++;
            }
        }

        logger?.LogInformation(
            "Exterior walls: {Exterior}/{Total} on perimeter ({Interior} interior filtered out, {Primary} primary, {Recovered} recovered by hull)",
            perimeter.Count,
            segments.Count,
            segments.Count - perimeter.Count,
            primaryIds.Count,
            recovered);

        return perimeter;
    }

    /// <summary>Центроид осей стен вида — для наружной стороны без <see cref="Wall.Orientation"/>.</summary>
    public static XYZ ComputeBuildingCentroid(IList<Wall> walls)
    {
        var mids = new List<XYZ>();

        foreach (Wall wall in walls)
        {
            if (wall.Location is LocationCurve lc)
            {
                mids.Add(lc.Curve.Evaluate(0.5, true));
            }
        }

        return mids.Count == 0 ? XYZ.Zero : VectorHelper.CalculateCentroid(mids);
    }

    private static List<WallSegmentInfo> BuildSegmentInfos(IList<Wall> walls, XYZ centroid)
    {
        List<WallSegmentInfo> segments = [];

        foreach (Wall wall in walls)
        {
            if (wall.Location is not LocationCurve lc || lc.Curve is not Line line)
            {
                continue;
            }

            XYZ wallAxis = VectorHelper.CanonicalGridDirection(line.Direction);
            if (wallAxis.IsZeroLength())
            {
                continue;
            }

            BandAxisKey axisKey = BandAxisKey.From(wallAxis);
            XYZ perpAxis = axisKey.PerpAxis;
            XYZ mid = line.Evaluate(0.5, true);
            double halfWidth = wall.Width * 0.5;
            XYZ sidePlus = mid + (perpAxis * halfWidth);
            XYZ sideMinus = mid - (perpAxis * halfWidth);
            double outwardSign = (mid - centroid).DotProduct(perpAxis) >= 0 ? 1.0 : -1.0;
            XYZ outward = perpAxis * outwardSign;

            XYZ exteriorOffsetDir = (sidePlus - centroid).DotProduct(outward) >= (sideMinus - centroid).DotProduct(outward)
                ? perpAxis
                : -perpAxis;

            XYZ outerStart = line.GetEndPoint(0) + (exteriorOffsetDir * halfWidth);
            XYZ outerEnd = line.GetEndPoint(1) + (exteriorOffsetDir * halfWidth);
            XYZ outerMid = new XYZ(
                (outerStart.X + outerEnd.X) * 0.5,
                (outerStart.Y + outerEnd.Y) * 0.5,
                (outerStart.Z + outerEnd.Z) * 0.5);

            segments.Add(new WallSegmentInfo(
                wall,
                axisKey,
                mid.DotProduct(perpAxis),
                outerStart,
                outerEnd,
                outerMid));
        }

        return segments;
    }

    private readonly struct BandAxisKey : IEquatable<BandAxisKey>
    {
        public BandAxisKey(double ax, double ay)
        {
            Ax = ax;
            Ay = ay;
        }

        public double Ax { get; }

        public double Ay { get; }

        public XYZ PerpAxis
        {
            get
            {
                XYZ axis = new(Ax, Ay, 0);
                XYZ perp = XYZ.BasisZ.CrossProduct(axis);
                return perp.IsZeroLength() ? perp : perp.Normalize();
            }
        }

        public static BandAxisKey From(XYZ wallAxis) =>
            new(Math.Round(wallAxis.X, 6), Math.Round(wallAxis.Y, 6));

        public bool Equals(BandAxisKey other) => Ax == other.Ax && Ay == other.Ay;

        public override bool Equals(object obj) => obj is BandAxisKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return (Ax.GetHashCode() * 397) ^ Ay.GetHashCode();
            }
        }
    }

    private sealed record WallSegmentInfo(
        Wall Wall,
        BandAxisKey AxisKey,
        double PerpOffset,
        XYZ OuterStart,
        XYZ OuterEnd,
        XYZ OuterMid);
}
