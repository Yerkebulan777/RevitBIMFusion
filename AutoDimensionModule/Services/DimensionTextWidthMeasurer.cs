using Autodesk.Revit.DB;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal readonly record struct DimensionTextWidthStyle(DimensionType DimensionType, DimensionTextShiftSizing Sizing);

internal sealed class DimensionTextWidthMeasurer(Document doc, View view, IReadOnlyList<DimensionTextWidthStyle> styles, ILogger? logger)
{
    private readonly record struct TextNoteSize(double Width, double Height, TopologyPoint CenterFromAnchor);

    private const string TemporaryTextTypePrefix = "RevitBIMFusion DIM measure ";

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

    private TextNoteType? _baseTextNoteType;
    private bool _baseTextNoteTypeResolved;
    private TextOutlineSizing? _referenceOutline;
    private readonly Dictionary<(long TypeId, string Text), DimensionTextGlyphMetrics> _glyphs = [];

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

    internal bool TryMeasureTextWidth(Dimension dimension, DimensionSegment? segment, out double width)
    {
        if (TryMeasureGlyphMetrics(dimension, segment, out DimensionTextGlyphMetrics metrics))
        {
            width = metrics.Width;
            return true;
        }

        width = 0;
        return false;
    }

    internal bool TryMeasureGlyphMetrics(Dimension dimension, DimensionSegment? segment, out DimensionTextGlyphMetrics metrics)
    {
        string text = segment is null
            ? DimensionTextDisplayText.Format(
                dimension.Above, dimension.Prefix, dimension.ValueString, dimension.Suffix, dimension.Below)
            : DimensionTextDisplayText.Format(
                segment.Above, segment.Prefix, segment.ValueString, segment.Suffix, segment.Below);
        if (string.IsNullOrEmpty(text))
        {
            double? val = segment?.Value ?? (dimension.Segments.IsEmpty ? dimension.Value : null);
            text = val.HasValue ? Math.Round(UnitManager.FootToMm(val.Value)).ToString() : ThreeDigitSample;
        }

        (long TypeId, string Text) key = (TopologyXyz.GetRawElementId(dimension.DimensionType.Id), text);
        if (_glyphs.TryGetValue(key, out metrics))
        {
            return true;
        }

        Parameter? offset = dimension.DimensionType.get_Parameter(BuiltInParameter.TEXT_DIST_TO_LINE);
        Parameter? textSize = dimension.DimensionType.get_Parameter(BuiltInParameter.TEXT_SIZE);
        if (offset is null || textSize is null)
        {
            metrics = default;
            return false;
        }

        // Высота глифа — TEXT_SIZE на виде; bbox TextNote выше из‑за interline и даёт сдвиг контура вверх.
        double height = textSize.AsDouble() * view.Scale;
        if (height <= 0)
        {
            metrics = default;
            return false;
        }

        double textOffset = offset.AsDouble() * view.Scale;
        if (TryMeasureTextNote(dimension.DimensionType, text, out TextNoteSize size))
        {
            metrics = new DimensionTextGlyphMetrics(
                size.Width, height, textOffset, size.CenterFromAnchor);
        }
        else
        {
            DimensionTextShiftSizing? matchingSizing = null;
            foreach (DimensionTextWidthStyle style in styles)
            {
                if (style.DimensionType.Id == dimension.DimensionType.Id)
                {
                    matchingSizing = style.Sizing;
                    break;
                }
            }

            double width = matchingSizing?.MeasureWidth(text) ?? (height * 3);
            metrics = new DimensionTextGlyphMetrics(width, height, textOffset, default);
        }

        _glyphs[key] = metrics;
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
            TextNoteType? baseType = GetBaseTextNoteType();
            if (baseType is null)
            {
                return false;
            }

            var textType = (TextNoteType)baseType.Duplicate($"{TemporaryTextTypePrefix}{Guid.NewGuid():N}");
            if (!CopyTextAppearance(textType, dimensionType))
            {
                return false;
            }

            TextNote note = TextNote.Create(doc, view.Id, XYZ.Zero, text, textType.Id);
            note.HorizontalAlignment = HorizontalTextAlignment.Center;
            note.VerticalAlignment = VerticalTextAlignment.Middle;
            doc.Regenerate();
            if (!TryAlignBaseDirection(note))
            {
                return false;
            }

            using BoundingBoxXYZ? box = note.get_BoundingBox(view);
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

            size = new TextNoteSize(width, height, CenterFromAnchor(note, box));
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

    private TextNoteType? GetBaseTextNoteType()
    {
        if (_baseTextNoteTypeResolved)
        {
            return _baseTextNoteType;
        }

        using var collector = new FilteredElementCollector(doc);
        _baseTextNoteType = collector
            .OfClass(typeof(TextNoteType))
            .WhereElementIsElementType()
            .Cast<TextNoteType>()
            .FirstOrDefault(type => !type.Name.StartsWith(TemporaryTextTypePrefix, StringComparison.Ordinal));
        _baseTextNoteTypeResolved = true;
        return _baseTextNoteType;
    }

    private bool TryAlignBaseDirection(TextNote note)
    {
        XYZ baseDirection = note.BaseDirection;
        if (baseDirection.GetLength() <= 1e-9)
        {
            return false;
        }

        XYZ normalizedBaseDirection = baseDirection.Normalize();
        double angle = Math.Atan2(
            normalizedBaseDirection.CrossProduct(XYZ.BasisX).Z,
            normalizedBaseDirection.DotProduct(XYZ.BasisX));
        if (Math.Abs(angle) > 1e-9)
        {
            Line axis = Line.CreateBound(note.Coord, note.Coord + XYZ.BasisZ);
            ElementTransformUtils.RotateElement(doc, note.Id, axis, angle);
            doc.Regenerate();
        }

        return note.BaseDirection.Normalize().DotProduct(XYZ.BasisX) >= 1 - 1e-9;
    }

    private static TopologyPoint CenterFromAnchor(TextNote note, BoundingBoxXYZ box)
    {
        XYZ along = note.BaseDirection;
        XYZ up = note.UpDirection;
        if (along.GetLength() <= 1e-9 || up.GetLength() <= 1e-9)
        {
            return default;
        }

        XYZ coord = note.Coord;
        XYZ alongUnit = along.Normalize();
        XYZ upUnit = up.Normalize();
        Transform transform = box.Transform;
        XYZ min = box.Min;
        XYZ max = box.Max;
        double sumX = 0;
        double sumY = 0;
        XYZ[] locals =
        [
            new(min.X, min.Y, min.Z),
            new(max.X, min.Y, min.Z),
            new(min.X, max.Y, min.Z),
            new(max.X, max.Y, min.Z),
        ];
        foreach (XYZ local in locals)
        {
            XYZ world = transform.OfPoint(local);
            sumX += world.X;
            sumY += world.Y;
        }

        XYZ delta = new XYZ(sumX / locals.Length, sumY / locals.Length, coord.Z) - coord;
        return new TopologyPoint(delta.DotProduct(alongUnit), delta.DotProduct(upUnit));
    }

    private static bool CopyTextAppearance(TextNoteType target, DimensionType source)
    {
        bool anyCopied = false;
        foreach (BuiltInParameter parameterId in _textParameters)
        {
            Parameter? sourceParameter = source.get_Parameter(parameterId);
            Parameter? targetParameter = target.get_Parameter(parameterId);
            if (sourceParameter is null
                || targetParameter is null
                || targetParameter.IsReadOnly
                || targetParameter.StorageType != sourceParameter.StorageType)
            {
                continue;
            }

            switch (sourceParameter.StorageType)
            {
                case StorageType.String:
                    string? value = sourceParameter.AsString();
                    if (value is not null && targetParameter.Set(value))
                    {
                        anyCopied = true;
                    }

                    break;
                case StorageType.Double:
                    if (targetParameter.Set(sourceParameter.AsDouble()))
                    {
                        anyCopied = true;
                    }

                    break;
                case StorageType.Integer:
                    if (targetParameter.Set(sourceParameter.AsInteger()))
                    {
                        anyCopied = true;
                    }

                    break;
            }
        }

        Parameter? textBoxVisibility = target.get_Parameter(BuiltInParameter.TEXT_BOX_VISIBILITY);
        if (textBoxVisibility is { IsReadOnly: false, StorageType: StorageType.Integer })
        {
            textBoxVisibility.Set(0);
        }

        return anyCopied;
    }
}
