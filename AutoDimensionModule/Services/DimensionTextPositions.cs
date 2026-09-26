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

    internal static bool TryReadLayoutSegments(
        Dimension dimension,
        List<TextLayoutSegment> segments,
        List<DimensionSegment?> handles)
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

            // WHY: пустой или непрочитанный текст — эталона нет: не раскладывается и не препятствие.
            VisibleText text = ReadVisibleText(dimension, segment);
            if (text.IsEmpty)
            {
                continue;
            }

            XYZ segmentCenter = new(position.X, position.Y, cutZ);
            segments.Add(new TextLayoutSegment(segment.Value.Value, segmentCenter, text));
            handles.Add(segment);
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

        VisibleText wholeText = ReadVisibleText(dimension, segment: null);
        if (wholeText.IsEmpty)
        {
            return false;
        }

        XYZ wholeCenter = new(whole.X, whole.Y, cutZ);
        segments.Add(new TextLayoutSegment(dimension.Value.Value, wholeCenter, wholeText));
        handles.Add(null);
        return true;
    }

    internal static VisibleText ReadVisibleText(Dimension dimension, DimensionSegment? segment)
    {
        try
        {
            return segment is not null
                ? LabelLayoutConfig.ReadVisibleText(segment.ValueString, segment.Prefix, segment.Suffix, segment.ValueOverride)
                : LabelLayoutConfig.ReadVisibleText(dimension.ValueString, dimension.Prefix, dimension.Suffix, dimension.ValueOverride);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return default;
        }
    }
}
