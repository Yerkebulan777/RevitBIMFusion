using Autodesk.Revit.DB;

namespace AutoDimensionModule.TextLayout;

internal static class DimensionTextPositions
{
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
        bool anySegment = false;
        foreach (DimensionSegment segment in dimension.Segments)
        {
            anySegment = true;
            if (!TryRead(dimension, segment, out XYZ position) || !segment.Value.HasValue)
            {
                continue;
            }

            VisibleText text = ReadVisibleText(dimension, segment);
            if (text.IsEmpty)
            {
                continue;
            }

            var textPosition = new LabelPoint(position.X, position.Y);
            segments.Add(new TextLayoutSegment(segment.Value.Value, textPosition, text));
            handles.Add(segment);
        }

        if (segments.Count > 0)
        {
            return true;
        }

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

        var wholeTextPosition = new LabelPoint(whole.X, whole.Y);
        segments.Add(new TextLayoutSegment(dimension.Value.Value, wholeTextPosition, wholeText));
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
