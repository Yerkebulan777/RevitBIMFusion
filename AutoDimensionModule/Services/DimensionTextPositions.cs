using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal static class DimensionTextPositions
{
    internal static bool IsPointOnCurve(Curve curve, XYZ position)
    {
        if (curve is Line line)
        {
            XYZ origin = line.IsBound ? line.GetEndPoint(0) : line.Origin;
            XYZ dir = new XYZ(line.Direction.X, line.Direction.Y, 0);
            if (dir.IsZeroLength())
            {
                return false;
            }

            XYZ planar = new(position.X - origin.X, position.Y - origin.Y, 0);
            double distance = Math.Abs(planar.CrossProduct(dir.Normalize()).Z);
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
            return new XYZ(delta.X, delta.Y, 0).GetLength() <= 1e-4;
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
        List<DimensionTextLayoutSegment> segments,
        List<DimensionSegment?>? handles,
        double cutZ)
    {
        int index = 0;
        bool anySegment = false;
        foreach (DimensionSegment segment in dimension.Segments)
        {
            anySegment = true;
            if (!TryRead(dimension, segment, out XYZ position) || !segment.Value.HasValue)
            {
                continue;
            }

            segments.Add(new DimensionTextLayoutSegment(index, segment.Value.Value, new XYZ(position.X, position.Y, cutZ)));
            handles?.Add(segment);
            index++;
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

        segments.Add(new DimensionTextLayoutSegment(0, dimension.Value.Value, new XYZ(whole.X, whole.Y, cutZ)));
        handles?.Add(null);
        return true;
    }
}
