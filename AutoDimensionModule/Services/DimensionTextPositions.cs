using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal static class DimensionTextPositions
{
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
        List<DimensionSegment?>? handles)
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

            segments.Add(new DimensionTextLayoutSegment(index, segment.Value.Value, TopologyXyz.ToTopologyPoint(position)));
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

        segments.Add(new DimensionTextLayoutSegment(0, dimension.Value.Value, TopologyXyz.ToTopologyPoint(whole)));
        handles?.Add(null);
        return true;
    }
}
