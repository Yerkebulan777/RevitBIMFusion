using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Находит стены наружного периметра: seed по крайним полосам, итеративный рост concave hull,
/// достройка коллинеарных сегментов на той же линии фасада.</summary>
public static class ExteriorWallFinder
{
    private const double BandGapMm = 200.0;

    private const double CornerMergeMm = 150.0;

    // WHY: 300 мм — ступенчатые/re-entrant сегменты часто не попадают при 200 мм.
    private const double EdgeMatchMm = 300.0;

    private const int MaxHullIterations = 10;

    public static List<Wall> FindPerimeterWalls(IList<Wall> walls, ILogger? logger = null)
    {
        XYZ centroid = ComputeBuildingCentroid(walls);
        List<WallSegmentInfo> segments = BuildSegmentInfos(walls, centroid);
        int skippedNonLinear = walls.Count - segments.Count;

        if (segments.Count == 0)
        {
            logger?.LogInformation("Exterior wall finder: no linear walls ({Skipped} skipped)", skippedNonLinear);
            return [];
        }

        double bandGap = UnitManager.MmToFoot(BandGapMm);
        double mergeTolerance = UnitManager.MmToFoot(CornerMergeMm);
        double edgeTolerance = UnitManager.MmToFoot(EdgeMatchMm);

        var primaryIds = CollectPrimaryBandIds(segments, bandGap);
        var accepted = new HashSet<ElementId>(primaryIds);
        int hullExpanded = ExpandByHullBoundary(segments, accepted, mergeTolerance, edgeTolerance);
        int bandFilled = FillCollinearBands(segments, accepted, bandGap);

        List<XYZ> finalHull = BuildHullFromAccepted(segments, accepted, mergeTolerance);
        int finalRecovered = RecoverFromHull(segments, accepted, finalHull, edgeTolerance);
        bandFilled += FillCollinearBands(segments, accepted, bandGap);

        var perimeter = new List<Wall>();
        var seen = new HashSet<ElementId>();

        foreach (WallSegmentInfo info in segments)
        {
            if (accepted.Contains(info.Wall.Id) && seen.Add(info.Wall.Id))
            {
                perimeter.Add(info.Wall);
            }
        }

        logger?.LogInformation(
            "Exterior walls: {Exterior}/{Total} linear on perimeter ({Filtered} filtered, {Skipped} non-linear skipped, seed {Seed}, hull +{Hull}, bands +{Bands}, final +{Final})",
            perimeter.Count,
            segments.Count,
            segments.Count - perimeter.Count,
            skippedNonLinear,
            primaryIds.Count,
            hullExpanded,
            bandFilled,
            finalRecovered);

        return perimeter;
    }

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

    private static HashSet<ElementId> CollectPrimaryBandIds(IReadOnlyList<WallSegmentInfo> segments, double bandGapFt)
    {
        var primaryIds = new HashSet<ElementId>();

        foreach (IGrouping<BandAxisKey, WallSegmentInfo> axisGroup in segments.GroupBy(s => s.AxisKey))
        {
            double minOffset = axisGroup.Min(s => s.PerpOffset);
            double maxOffset = axisGroup.Max(s => s.PerpOffset);

            foreach (WallSegmentInfo info in axisGroup)
            {
                if (info.PerpOffset <= minOffset + bandGapFt || info.PerpOffset >= maxOffset - bandGapFt)
                {
                    primaryIds.Add(info.Wall.Id);
                }
            }
        }

        return primaryIds;
    }

    private static int ExpandByHullBoundary(
        IReadOnlyList<WallSegmentInfo> segments,
        HashSet<ElementId> accepted,
        double mergeToleranceFt,
        double edgeToleranceFt)
    {
        int added = 0;

        for (int iteration = 0; iteration < MaxHullIterations; iteration++)
        {
            List<XYZ> hull = BuildHullFromAccepted(segments, accepted, mergeToleranceFt);
            if (hull.Count < 3)
            {
                break;
            }

            int iterationAdded = 0;
            foreach (WallSegmentInfo info in segments)
            {
                if (accepted.Contains(info.Wall.Id))
                {
                    continue;
                }

                if (IsOnHullBoundary(info, hull, edgeToleranceFt))
                {
                    accepted.Add(info.Wall.Id);
                    iterationAdded++;
                }
            }

            added += iterationAdded;
            if (iterationAdded == 0)
            {
                break;
            }
        }

        return added;
    }

    private static int RecoverFromHull(
        IReadOnlyList<WallSegmentInfo> segments,
        HashSet<ElementId> accepted,
        IReadOnlyList<XYZ> hull,
        double edgeToleranceFt)
    {
        if (hull.Count < 3)
        {
            return 0;
        }

        int added = 0;
        foreach (WallSegmentInfo info in segments)
        {
            if (accepted.Contains(info.Wall.Id))
            {
                continue;
            }

            if (IsOnHullBoundary(info, hull, edgeToleranceFt))
            {
                accepted.Add(info.Wall.Id);
                added++;
            }
        }

        return added;
    }

    private static int FillCollinearBands(IReadOnlyList<WallSegmentInfo> segments, HashSet<ElementId> accepted, double bandGapFt)
    {
        int added = 0;

        foreach (WallSegmentInfo info in segments)
        {
            if (accepted.Contains(info.Wall.Id))
            {
                continue;
            }

            foreach (WallSegmentInfo other in segments)
            {
                if (!accepted.Contains(other.Wall.Id))
                {
                    continue;
                }

                if (info.AxisKey.Equals(other.AxisKey) &&
                    Math.Abs(info.PerpOffset - other.PerpOffset) <= bandGapFt)
                {
                    accepted.Add(info.Wall.Id);
                    added++;
                    break;
                }
            }
        }

        return added;
    }

    private static List<XYZ> BuildHullFromAccepted(
        IReadOnlyList<WallSegmentInfo> segments,
        HashSet<ElementId> accepted,
        double mergeToleranceFt)
    {
        var corners = new List<XYZ>(accepted.Count * 2);
        foreach (WallSegmentInfo info in segments)
        {
            if (accepted.Contains(info.Wall.Id))
            {
                corners.Add(info.OuterStart);
                corners.Add(info.OuterEnd);
            }
        }

        return corners.Count == 0 ? [] : ConcaveHullHelper.Build2D(corners, mergeToleranceFt);
    }

    /// <summary>На границе hull: отрезок грани на ребре или середина у контура; середина не внутри полигона.</summary>
    private static bool IsOnHullBoundary(WallSegmentInfo info, IReadOnlyList<XYZ> hull, double edgeToleranceFt)
    {
        if (ConcaveHullHelper.ContainsPointStrictlyInside2D(info.OuterMid, hull))
        {
            return false;
        }

        if (ConcaveHullHelper.SegmentOnBoundary2D(info.OuterStart, info.OuterEnd, hull, edgeToleranceFt))
        {
            return true;
        }

        return ConcaveHullHelper.DistanceToBoundary2D(info.OuterMid, hull) <= edgeToleranceFt;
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
