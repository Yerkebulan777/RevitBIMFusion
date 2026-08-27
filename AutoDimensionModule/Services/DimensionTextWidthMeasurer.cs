using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal readonly record struct DimensionTextWidthStyle(DimensionType DimensionType, DimensionTextShiftSizing Sizing);

internal sealed class DimensionTextWidthMeasurer(Document doc, View view, IReadOnlyList<DimensionTextWidthStyle> styles, ILogger? logger)
{
    private readonly record struct TextNoteSize(double Width, double Height);

    private static readonly BuiltInParameter[] _textParameters =
    [
        BuiltInParameter.TEXT_FONT,
        BuiltInParameter.TEXT_SIZE,
        BuiltInParameter.TEXT_STYLE_BOLD,
        BuiltInParameter.TEXT_STYLE_ITALIC,
        BuiltInParameter.TEXT_STYLE_UNDERLINE,
        BuiltInParameter.TEXT_WIDTH_SCALE,
    ];

    private const string ThreeDigitSample = "000";

    private TextOutlineSizing? _referenceOutline;

    internal TextOutlineSizing MeasureReferenceOutline()
    {
        if (_referenceOutline is { } cached)
        {
            return cached;
        }

        double maxWidth = 0;
        double maxHeight = 0;
        double maxClearance = 0;
        var measuredTypeIds = new HashSet<ElementId>();
        foreach (DimensionTextWidthStyle style in styles)
        {
            if (!measuredTypeIds.Add(style.DimensionType.Id))
            {
                continue;
            }

            double width = TryMeasureTextNote(style.DimensionType, ThreeDigitSample, out TextNoteSize measured)
                ? measured.Width + (style.Sizing.ClearanceFt * 2)
                : style.Sizing.MeasureWidth(ThreeDigitSample);
            maxWidth = Math.Max(maxWidth, width);
            maxHeight = Math.Max(maxHeight, style.Sizing.TextHeightFt);
            maxClearance = Math.Max(maxClearance, style.Sizing.ClearanceFt);
        }

        var outline = new TextOutlineSizing(maxWidth, maxHeight, maxClearance);
        _referenceOutline = outline;
        logger?.LogDebug(
            "dimensions text outline: sample {Sample}, width {WidthMm} mm, height {HeightMm} mm, clearance {ClearanceMm} mm",
            ThreeDigitSample,
            UnitManager.FootToMm(outline.Width),
            UnitManager.FootToMm(outline.Height),
            UnitManager.FootToMm(maxClearance));
        return outline;
    }

    internal bool TryMeasureGlyphMetrics(Dimension dimension, DimensionSegment? segment, out DimensionTextGlyphMetrics metrics)
    {
        if (!TryFormatDisplayedText(dimension, segment, out string text)
            || !TryMeasureTextNote(dimension.DimensionType, text, out TextNoteSize size))
        {
            metrics = default;
            return false;
        }

        Parameter? offset = dimension.DimensionType.get_Parameter(BuiltInParameter.TEXT_DIST_TO_LINE);
        if (offset is null)
        {
            metrics = default;
            return false;
        }

        metrics = new DimensionTextGlyphMetrics(size.Width, size.Height, offset.AsDouble() * view.Scale);
        return true;
    }

    private bool TryMeasureTextNote(DimensionType dimensionType, string text, out TextNoteSize size)
    {
        size = default;
        using var transaction = new SubTransaction(doc);
        if (transaction.Start() != TransactionStatus.Started)
        {
            return false;
        }

        try
        {
            TextNoteType? baseType = new FilteredElementCollector(doc)
                .OfClass(typeof(TextNoteType))
                .WhereElementIsElementType()
                .Cast<TextNoteType>()
                .FirstOrDefault();
            if (baseType is null)
            {
                return false;
            }

            var textType = (TextNoteType)baseType.Duplicate($"RevitBIMFusion DIM measure {Guid.NewGuid():N}");
            CopyTextAppearance(textType, dimensionType);

            TextNote note = TextNote.Create(doc, view.Id, XYZ.Zero, text, textType.Id);
            doc.Regenerate();
            BoundingBoxXYZ? box = note.get_BoundingBox(view);
            if (box is null)
            {
                return false;
            }

            double width = note.Width * view.Scale;
            double height = box.Max.Y - box.Min.Y;
            if (width <= 0 || height <= 0)
            {
                return false;
            }

            size = new TextNoteSize(width, height);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return false;
        }
        finally
        {
            if (transaction.GetStatus() == TransactionStatus.Started)
            {
                _ = transaction.RollBack();
            }
        }
    }

    private static bool TryFormatDisplayedText(Dimension dimension, DimensionSegment? segment, out string text)
    {
        string above = segment is null ? dimension.Above : segment.Above;
        string prefix = segment is null ? dimension.Prefix : segment.Prefix;
        string value = segment is null ? dimension.ValueString : segment.ValueString;
        string suffix = segment is null ? dimension.Suffix : segment.Suffix;
        string below = segment is null ? dimension.Below : segment.Below;
        var lines = new List<string>(3);
        if (!string.IsNullOrEmpty(above))
        {
            lines.Add(above);
        }

        string valueLine = string.Concat(prefix, value, suffix);
        if (!string.IsNullOrEmpty(valueLine))
        {
            lines.Add(valueLine);
        }

        if (!string.IsNullOrEmpty(below))
        {
            lines.Add(below);
        }

        text = string.Join(Environment.NewLine, lines);
        return lines.Count > 0;
    }

    private static void CopyTextAppearance(TextNoteType target, DimensionType source)
    {
        foreach (BuiltInParameter parameterId in _textParameters)
        {
            Parameter? sourceParameter = source.get_Parameter(parameterId);
            Parameter? targetParameter = target.get_Parameter(parameterId);
            if (sourceParameter is null || targetParameter is null || targetParameter.IsReadOnly)
            {
                continue;
            }

            switch (sourceParameter.StorageType)
            {
                case StorageType.String:
                    string? value = sourceParameter.AsString();
                    if (value is not null)
                    {
                        _ = targetParameter.Set(value);
                    }

                    break;
                case StorageType.Double:
                    _ = targetParameter.Set(sourceParameter.AsDouble());
                    break;
                case StorageType.Integer:
                    _ = targetParameter.Set(sourceParameter.AsInteger());
                    break;
            }
        }
    }
}
