using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PerimeterContourOffset
{
    internal readonly record struct Result(IReadOnlyList<Line> Lines, int OffsetCount, int FallbackCount);

    internal static Result Apply(IReadOnlyList<Line> contourLines, GridFloodFill? floodGrid)
    {
        if (contourLines is null || contourLines.Count == 0)
        {
            return new Result([], 0, 0);
        }

        double offsetDistance = UnitManager.MmToFoot(DimensionThresholds.PerimeterOffsetMm);
        XYZ normal = XYZ.BasisZ;
        TopologyPoint centroid = ComputeCentroid(contourLines);

        var result = new List<Line>(contourLines.Count);
        int offsetCount = 0;
        int fallbackCount = 0;

        foreach (Line source in contourLines)
        {
            double signedDistance = ResolveOutwardSign(source, offsetDistance, normal, centroid, floodGrid);

            Line working = source;
            if (TryOffsetLine(source, signedDistance, normal, out Line? offsetLine) && offsetLine is not null)
            {
                working = offsetLine;
                offsetCount++;
            }
            else
            {
                fallbackCount++;
            }

            result.Add(working);
        }

        return new Result(result, offsetCount, fallbackCount);
    }

    private static double ResolveOutwardSign(
        Line sample,
        double distance,
        XYZ normal,
        TopologyPoint centroid,
        GridFloodFill? floodGrid)
    {
        if (floodGrid is not null)
        {
            XYZ mid = Midpoint(sample);
            XYZ perp = XYZ.BasisZ.CrossProduct(sample.Direction);

            var plusProbe = new XYZ(mid.X + (perp.X * distance), mid.Y + (perp.Y * distance), 0);
            var minusProbe = new XYZ(mid.X - (perp.X * distance), mid.Y - (perp.Y * distance), 0);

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

        return SignedDistanceByCentroid(sample, distance, normal, centroid);
    }

    // Арифметически: середина офсетнутой линии = mid ± perp*d; наружу — та, что дальше от центроида.
    // Раньше здесь создавались две Revit-кривые через TryOffsetLine только ради выбора знака.
    private static double SignedDistanceByCentroid(Line sample, double distance, TopologyPoint centroid)
    {
        XYZ mid = Midpoint(sample);
        var midPlanar = new TopologyPoint(mid.X, mid.Y);
        XYZ perp = XYZ.BasisZ.CrossProduct(sample.Direction);

        var plusPlanar = new TopologyPoint(mid.X + (perp.X * distance), mid.Y + (perp.Y * distance));
        var minusPlanar = new TopologyPoint(mid.X - (perp.X * distance), mid.Y - (perp.Y * distance));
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

    private static TopologyPoint ComputeCentroid(IReadOnlyList<Line> lines)
    {
        double sumX = 0;
        double sumY = 0;
        int count = 0;

        foreach (Line line in lines)
        {
            XYZ start = line.GetEndPoint(0);
            XYZ end = line.GetEndPoint(1);
            sumX += start.X + end.X;
            sumY += start.Y + end.Y;
            count += 2;
        }

        return count == 0 ? new TopologyPoint(0, 0) : new TopologyPoint(sumX / count, sumY / count);
    }

    private static XYZ Midpoint(Line line) => (line.GetEndPoint(0) + line.GetEndPoint(1)) * 0.5;
}
