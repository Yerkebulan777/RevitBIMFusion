using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PerimeterContourOffset
{
    internal static IReadOnlyList<DimLine> Apply(IReadOnlyList<DimLine> contourLines, GridFloodFill? floodGrid)
    {
        if (contourLines is null || contourLines.Count == 0)
        {
            return [];
        }

        double offsetDistance = UnitManager.MmToFoot(DimensionThresholds.PerimeterOffsetMm);
        XYZ normal = XYZ.BasisZ;
        XYZ centroid = ComputeCentroid(contourLines);

        var result = new List<DimLine>(contourLines.Count);

        foreach (DimLine source in contourLines)
        {
            Line geometry = source.RequireGeometry();
            double signedDistance = ResolveOutwardSign(geometry, offsetDistance, centroid, floodGrid);

            Line working = geometry;
            if (TryOffsetLine(geometry, signedDistance, normal, out Line? offsetLine) && offsetLine is not null)
            {
                working = offsetLine;
            }

            XYZ outward = OutwardNormal(geometry, working, signedDistance);
            result.Add(OnLine(source, working, outward));
        }

        return result;
    }

    // Ось DimLine после отступа — та же прямая, что Geometry. Id уже снят с грани до отступа.
    private static DimLine OnLine(DimLine source, Line line, XYZ outward)
    {
        XYZ start = line.GetEndPoint(0);
        XYZ end = line.GetEndPoint(1);
        XYZ delta = end - start;
        if (delta.IsZeroLength())
        {
            return source with { Geometry = line, OutwardNormal = outward };
        }

        XYZ direction = delta.Normalize();
        XYZ perpendicular = XYZ.BasisZ.CrossProduct(direction);
        if (perpendicular.IsZeroLength())
        {
            return source with { Geometry = line, OutwardNormal = outward };
        }

        perpendicular = perpendicular.Normalize();
        return source with
        {
            Direction = direction,
            Perpendicular = perpendicular,
            AlongMin = start.DotProduct(direction),
            AlongMax = end.DotProduct(direction),
            PerpOffset = start.DotProduct(perpendicular),
            Geometry = line,
            OutwardNormal = outward,
        };
    }

    private static double ResolveOutwardSign(
        Line sample,
        double distance,
        XYZ centroid,
        GridFloodFill? floodGrid)
    {
        if (floodGrid is not null)
        {
            XYZ mid = Midpoint(sample);
            XYZ perp = XYZ.BasisZ.CrossProduct(sample.Direction);
            double offsetX = perp.X * distance;
            double offsetY = perp.Y * distance;

            var plusProbe = new XYZ(mid.X + offsetX, mid.Y + offsetY, mid.Z);
            var minusProbe = new XYZ(mid.X - offsetX, mid.Y - offsetY, mid.Z);

            bool plusOutside = floodGrid.IsOutside(plusProbe.X, plusProbe.Y);
            bool minusOutside = floodGrid.IsOutside(minusProbe.X, minusProbe.Y);

            if (plusOutside && !minusOutside)
            {
                return -distance;
            }

            if (minusOutside && !plusOutside)
            {
                return distance;
            }
        }

        return SignedDistanceByCentroid(sample, distance, centroid);
    }

    private static XYZ OutwardNormal(Line original, Line working, double signedDistance)
    {
        XYZ moved = Midpoint(working) - Midpoint(original);
        var planar = new XYZ(moved.X, moved.Y, 0);
        if (!planar.IsZeroLength())
        {
            return planar.Normalize();
        }

        XYZ perpendicular = XYZ.BasisZ.CrossProduct(original.Direction);
        if (perpendicular.IsZeroLength())
        {
            return XYZ.BasisY;
        }

        XYZ unit = perpendicular.Normalize();
        XYZ outward = signedDistance < 0 ? unit : unit.Negate();
        return outward;
    }

    // Арифметически: середина офсетнутой линии = mid ± perp*d; наружу — та, что дальше от центроида.
    // Раньше здесь создавались две Revit-кривые через TryOffsetLine только ради выбора знака.
    private static double SignedDistanceByCentroid(Line sample, double distance, XYZ centroid)
    {
        XYZ mid = Midpoint(sample);
        var midPlanar = new XYZ(mid.X, mid.Y, centroid.Z);
        XYZ perp = XYZ.BasisZ.CrossProduct(sample.Direction);
        double offsetX = perp.X * distance;
        double offsetY = perp.Y * distance;

        var plusPlanar = new XYZ(mid.X + offsetX, mid.Y + offsetY, centroid.Z);
        var minusPlanar = new XYZ(mid.X - offsetX, mid.Y - offsetY, centroid.Z);
        double baseDist = midPlanar.DistanceTo(centroid);
        double plusDist = plusPlanar.DistanceTo(centroid);
        double minusDist = minusPlanar.DistanceTo(centroid);
        double signedDistance = plusDist > baseDist
            ? distance
            : minusDist > baseDist
                ? -distance
                : distance;
        return signedDistance;
    }

    private static bool TryOffsetLine(Line line, double signedDistance, XYZ normal, out Line? offsetLine)
    {
        offsetLine = null;

        try
        {
            Curve? offsetCurve = line.CreateOffset(signedDistance, normal);
            if (offsetCurve is Line result)
            {
                offsetLine = result;
                return true;
            }
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return false;
        }
        catch (Autodesk.Revit.Exceptions.ArgumentException)
        {
            return false;
        }

        return false;
    }

    private static XYZ ComputeCentroid(IReadOnlyList<DimLine> lines)
    {
        double sumX = 0;
        double sumY = 0;
        int count = 0;

        foreach (DimLine contourLine in lines)
        {
            Line geometry = contourLine.RequireGeometry();
            XYZ start = geometry.GetEndPoint(0);
            XYZ end = geometry.GetEndPoint(1);
            sumX += start.X + end.X;
            sumY += start.Y + end.Y;
            count += 2;
        }

        if (count == 0)
        {
            return XYZ.Zero;
        }

        double cutZ = lines[0].RequireGeometry().GetEndPoint(0).Z;
        double averageX = sumX / count;
        double averageY = sumY / count;
        return new XYZ(averageX, averageY, cutZ);
    }

    private static XYZ Midpoint(Line line)
    {
        XYZ start = line.GetEndPoint(0);
        XYZ end = line.GetEndPoint(1);
        return (start + end) * 0.5;
    }
}
