using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;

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

    internal static bool TryReadLayoutSegments(Dimension dimension, List<TextLayoutSegment> segments, List<DimensionSegment?>? handles, out int textPositionReads)
    {
        double cutZ = PlanDimensionSettings.CutZ;
        bool anySegment = false;
        textPositionReads = 0;
        foreach (DimensionSegment segment in dimension.Segments)
        {
            anySegment = true;
            textPositionReads++;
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
        if (anySegment || !dimension.Value.HasValue)
        {
            return false;
        }

        textPositionReads++;
        if (!TryRead(dimension, segment: null, out XYZ whole))
        {
            return false;
        }

        XYZ wholeCenter = new(whole.X, whole.Y, cutZ);
        segments.Add(new TextLayoutSegment(dimension.Value.Value, wholeCenter));
        handles?.Add(null);
        return true;
    }
}
