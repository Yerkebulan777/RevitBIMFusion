using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PerimeterContourOffset
{
    internal readonly record struct Result(IReadOnlyList<PerimeterContour.ContourLine> Lines, int OffsetCount, int FallbackCount);

    internal static Result Apply(IReadOnlyList<PerimeterContour.ContourLine> contourLines, GridFloodFill? floodGrid)
    {
        if (contourLines is null || contourLines.Count == 0)
        {
            return new Result([], 0, 0);
        }

        double offsetDistance = UnitManager.MmToFoot(DimensionThresholds.PerimeterOffsetMm);
        XYZ normal = XYZ.BasisZ;
        XYZ centroid = ComputeCentroid(contourLines);

        var result = new List<PerimeterContour.ContourLine>(contourLines.Count);
        int offsetCount = 0;
        int fallbackCount = 0;

        foreach (PerimeterContour.ContourLine source in contourLines)
        {
            double signedDistance = ResolveOutwardSign(source.Geometry, offsetDistance, centroid, floodGrid);

            Line working = source.Geometry;
            if (TryOffsetLine(source.Geometry, signedDistance, normal, out Line? offsetLine) && offsetLine is not null)
            {
                working = offsetLine;
                offsetCount++;
            }
            else
            {
                fallbackCount++;
            }

            XYZ outward = OutwardNormal(source.Geometry, working, signedDistance);
            result.Add(source with { Geometry = working, OutwardNormal = outward });
        }

        return new Result(result, offsetCount, fallbackCount);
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

            var plusProbe = new XYZ(mid.X + (perp.X * distance), mid.Y + (perp.Y * distance), mid.Z);
            var minusProbe = new XYZ(mid.X - (perp.X * distance), mid.Y - (perp.Y * distance), mid.Z);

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
        XYZ planar = new XYZ(moved.X, moved.Y, 0);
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
        return signedDistance < 0 ? unit : unit.Negate();
    }

    // Арифметически: середина офсетнутой линии = mid ± perp*d; наружу — та, что дальше от центроида.
    // Раньше здесь создавались две Revit-кривые через TryOffsetLine только ради выбора знака.
    private static double SignedDistanceByCentroid(Line sample, double distance, XYZ centroid)
    {
        XYZ mid = Midpoint(sample);
        XYZ midPlanar = new XYZ(mid.X, mid.Y, centroid.Z);
        XYZ perp = XYZ.BasisZ.CrossProduct(sample.Direction);

        XYZ plusPlanar = new XYZ(mid.X + (perp.X * distance), mid.Y + (perp.Y * distance), centroid.Z);
        XYZ minusPlanar = new XYZ(mid.X - (perp.X * distance), mid.Y - (perp.Y * distance), centroid.Z);
        double baseDist = midPlanar.DistanceTo(centroid);

        return plusPlanar.DistanceTo(centroid) > baseDist
            ? distance
            : minusPlanar.DistanceTo(centroid) > baseDist
                ? -distance
                : distance;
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

    private static XYZ ComputeCentroid(IReadOnlyList<PerimeterContour.ContourLine> lines)
    {
        double sumX = 0;
        double sumY = 0;
        int count = 0;

        foreach (PerimeterContour.ContourLine contourLine in lines)
        {
            XYZ start = contourLine.Geometry.GetEndPoint(0);
            XYZ end = contourLine.Geometry.GetEndPoint(1);
            sumX += start.X + end.X;
            sumY += start.Y + end.Y;
            count += 2;
        }

        if (count == 0)
        {
            return XYZ.Zero;
        }

        double cutZ = lines[0].Geometry.GetEndPoint(0).Z;
        return new XYZ(sumX / count, sumY / count, cutZ);
    }

    private static XYZ Midpoint(Line line) => (line.GetEndPoint(0) + line.GetEndPoint(1)) * 0.5;
}
