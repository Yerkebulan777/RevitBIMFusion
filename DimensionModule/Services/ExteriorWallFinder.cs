using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Находит стены наружного периметра: для каждого направления оси оставляет стены
/// на минимальной/максимальной перпендикулярной координате (крайние «полосы» фасада).</summary>
public static class ExteriorWallFinder
{
    // WHY: совпадает с CollinearGapMm — колонны/стыки на одной линии фасада не разрывают полосу.
    private const double BandGapMm = 200.0;

    public static List<Wall> FindPerimeterWalls(IList<Wall> walls, ILogger? logger = null)
    {
        List<WallBandInfo> segments = BuildBandInfos(walls);

        if (segments.Count == 0)
        {
            logger?.LogInformation("Exterior wall finder: no linear walls");
            return [];
        }

        double bandGap = UnitManager.MmToFoot(BandGapMm);
        var perimeterIds = new HashSet<ElementId>();

        foreach (IGrouping<BandAxisKey, WallBandInfo> axisGroup in segments.GroupBy(s => s.AxisKey))
        {
            double minOffset = axisGroup.Min(s => s.PerpOffset);
            double maxOffset = axisGroup.Max(s => s.PerpOffset);

            foreach (WallBandInfo info in axisGroup)
            {
                if (info.PerpOffset <= minOffset + bandGap || info.PerpOffset >= maxOffset - bandGap)
                {
                    perimeterIds.Add(info.Wall.Id);
                }
            }
        }

        var perimeter = new List<Wall>();
        var seen = new HashSet<ElementId>();

        foreach (WallBandInfo info in segments)
        {
            if (perimeterIds.Contains(info.Wall.Id) && seen.Add(info.Wall.Id))
            {
                perimeter.Add(info.Wall);
            }
        }

        logger?.LogInformation(
            "Exterior walls: {Exterior}/{Total} on perimeter ({Interior} interior filtered out)",
            perimeter.Count,
            segments.Count,
            segments.Count - perimeter.Count);

        return perimeter;
    }

    /// <summary>Центроид осей стен вида — для определения наружной стороны без <see cref="Wall.Orientation"/>.</summary>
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

    private static List<WallBandInfo> BuildBandInfos(IList<Wall> walls)
    {
        List<WallBandInfo> segments = [];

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

            XYZ mid = line.Evaluate(0.5, true);
            BandAxisKey axisKey = BandAxisKey.From(wallAxis);

            segments.Add(new WallBandInfo(
                wall,
                axisKey,
                mid.DotProduct(axisKey.PerpAxis)));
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

    private sealed record WallBandInfo(Wall Wall, BandAxisKey AxisKey, double PerpOffset);
}
