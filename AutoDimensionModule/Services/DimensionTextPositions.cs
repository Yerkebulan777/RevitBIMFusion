using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;

namespace AutoDimensionModule.Services;

internal static class DimensionTextPositions
{
    internal static bool IsPointOnCurve(Curve curve, XYZ position)
    {
        if (curve is Line line)
        {
            XYZ origin = line.IsBound ? line.GetEndPoint(0) : line.Origin;
            var dir = new XYZ(line.Direction.X, line.Direction.Y, 0);
            if (dir.IsZeroLength())
            {
                return false;
            }

            XYZ planar = new(position.X - origin.X, position.Y - origin.Y, 0);
            XYZ direction = dir.Normalize();
            double distance = Math.Abs(planar.CrossProduct(direction).Z);
            return distance <= 1e-4;
        }

        try
        {
            IntersectionResult? hit = curve.Project(position);
            if (hit is null)
            {
                return false;
            }

            XYZ delta = position - hit.XYZPoint;
            XYZ planar = new(delta.X, delta.Y, 0);
            return planar.GetLength() <= 1e-4;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return false;
        }
    }

    // WHY: у цепочки / equality / ordinate / spot slope getter бросает InvalidOperationException.
    internal static bool TryRead(Dimension dimension, DimensionSegment? segment, out XYZ position)
    {
        try
        {
            position = segment is not null ? segment.TextPosition : dimension.TextPosition;
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            position = XYZ.Zero;
            return false;
        }
    }

    internal static bool TryReadLayoutSegments(
        Dimension dimension,
        List<TextLayoutSegment> segments,
        List<DimensionSegment?>? handles)
    {
        double cutZ = PlanDimensionSettings.CutZ;
        bool anySegment = false;
        foreach (DimensionSegment segment in dimension.Segments)
        {
            anySegment = true;
            if (!TryRead(dimension, segment, out XYZ position) || !segment.Value.HasValue)
            {
                continue;
            }

            XYZ segmentCenter = new(position.X, position.Y, cutZ);
            segments.Add(new TextLayoutSegment(segment.Value.Value, segmentCenter));
            handles?.Add(segment);
        }

        if (segments.Count > 0)
        {
            return true;
        }

        // WHY: у цепочки Dimension.Value бросает тот же InvalidOperationException, что и IsLocked / TextPosition.
        if (anySegment
            || !dimension.Value.HasValue
            || !TryRead(dimension, segment: null, out XYZ whole))
        {
            return false;
        }

        XYZ wholeCenter = new(whole.X, whole.Y, cutZ);
        segments.Add(new TextLayoutSegment(dimension.Value.Value, wholeCenter));
        handles?.Add(null);
        return true;
    }
}
