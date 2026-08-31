using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal readonly record struct DimensionTextWidthStyle(DimensionType DimensionType, DimensionTextShiftSizing Sizing);

internal sealed class DimensionTextWidthMeasurer(Document doc, View view, IReadOnlyList<DimensionTextWidthStyle> styles, ILogger? logger)
{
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
    private readonly Dictionary<long, DimensionTextGlyphMetrics> _referenceGlyphs = [];

    internal TextOutlineSizing MeasureReferenceOutline()
    {
        if (_referenceOutline is { } cached)
        {
            return cached;
        }

        IEnumerable<DimensionType> dimensionTypes = styles.Select(static style => style.DimensionType);
        EnsureReferenceGlyphs(dimensionTypes);

        double maxWidth = 0;
        double maxHeight = 0;
        double maxClearance = 0;
        foreach (DimensionTextWidthStyle style in styles)
        {
            long typeId = ElementIdHelper.GetRaw(style.DimensionType.Id);
            double width;
            double height;
            if (_referenceGlyphs.TryGetValue(typeId, out DimensionTextGlyphMetrics metrics))
            {
                width = metrics.Width;
                height = metrics.Height;
            }
            else
            {
                width = style.Sizing.MeasureWidth(ThreeDigitSample);
                height = style.Sizing.TextHeightFt;
            }

            maxWidth = Math.Max(maxWidth, width);
            maxHeight = Math.Max(maxHeight, height);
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
        long typeId = ElementIdHelper.GetRaw(dimension.DimensionType.Id);
        if (!_referenceGlyphs.TryGetValue(typeId, out DimensionTextGlyphMetrics reference))
        {
            EnsureReferenceGlyphs([dimension.DimensionType]);
            if (!_referenceGlyphs.TryGetValue(typeId, out reference))
            {
                metrics = default;
                return false;
            }
        }

        string text = ResolveDisplayText(dimension, segment);
        metrics = reference with { Width = ScaleWidthFromReference(dimension.DimensionType, text, reference.Width) };
        return true;
    }

    private void EnsureReferenceGlyphs(IEnumerable<DimensionType> dimensionTypes)
    {
        using var transaction = new SubTransaction(doc);
        bool transactionStarted = transaction.Start() == TransactionStatus.Started;
        try
        {
            foreach (DimensionType dimensionType in dimensionTypes)
            {
                long typeId = ElementIdHelper.GetRaw(dimensionType.Id);
                if (_referenceGlyphs.ContainsKey(typeId))
                {
                    continue;
                }

                if (transactionStarted)
                {
                    MeasureReferenceGlyphInTransaction(dimensionType);
                }
                else
                {
                    StoreFallbackReferenceGlyph(dimensionType);
                }
            }
        }
        finally
        {
            if (transactionStarted && transaction.GetStatus() == TransactionStatus.Started)
            {
                _ = transaction.RollBack();
            }
        }
    }

    private void MeasureReferenceGlyphInTransaction(DimensionType dimensionType)
    {
        if (!TryReadTypeAppearance(dimensionType, out double height, out double textOffset))
        {
            return;
        }

        if (TryCreateReferenceNote(dimensionType, out TextNote note, out BoundingBoxXYZ box))
        {
            double width = note.Width * view.Scale;
            if (width > 0)
            {
                XYZ centerFromAnchor = CenterFromAnchor(note, box);
                StoreReferenceGlyph(
                    dimensionType,
                    new DimensionTextGlyphMetrics(width, height, textOffset, centerFromAnchor));
                return;
            }
        }

        StoreFallbackReferenceGlyph(dimensionType, height, textOffset);
    }

    private void StoreFallbackReferenceGlyph(DimensionType dimensionType)
    {
        if (!TryReadTypeAppearance(dimensionType, out double height, out double textOffset))
        {
            return;
        }

        StoreFallbackReferenceGlyph(dimensionType, height, textOffset);
    }

    private void StoreFallbackReferenceGlyph(DimensionType dimensionType, double height, double textOffset)
    {
        DimensionTextShiftSizing? sizing = FindSizing(dimensionType);
        double width = sizing?.MeasureWidth(ThreeDigitSample) ?? (height * 3);
        StoreReferenceGlyph(
            dimensionType,
            new DimensionTextGlyphMetrics(width, height, textOffset, default));
    }

    private void StoreReferenceGlyph(DimensionType dimensionType, DimensionTextGlyphMetrics metrics)
    {
        long typeId = ElementIdHelper.GetRaw(dimensionType.Id);
        if (!_referenceGlyphs.ContainsKey(typeId))
        {
            _referenceGlyphs[typeId] = metrics;
        }
    }

    private bool TryCreateReferenceNote(DimensionType dimensionType, out TextNote note, out BoundingBoxXYZ box)
    {
        note = null!;
        box = null!;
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

        TextNote created = TextNote.Create(doc, view.Id, XYZ.Zero, ThreeDigitSample, textType.Id);
        created.HorizontalAlignment = HorizontalTextAlignment.Center;
        created.VerticalAlignment = VerticalTextAlignment.Middle;
        doc.Regenerate();
        if (!TryAlignBaseDirection(created))
        {
            return false;
        }

        BoundingBoxXYZ? measuredBox = created.get_BoundingBox(view);
        if (measuredBox is null)
        {
            return false;
        }

        note = created;
        box = measuredBox;
        return true;
    }

    private double ScaleWidthFromReference(DimensionType dimensionType, string text, double referenceWidth)
    {
        if (string.Equals(text, ThreeDigitSample, StringComparison.Ordinal))
        {
            return referenceWidth;
        }

        DimensionTextShiftSizing? sizing = FindSizing(dimensionType);
        if (sizing is null)
        {
            return referenceWidth;
        }

        double referenceFormula = sizing.Value.MeasureWidth(ThreeDigitSample);
        double textFormula = sizing.Value.MeasureWidth(text);
        if (referenceFormula <= 0 || textFormula <= 0)
        {
            return referenceWidth;
        }

        return referenceWidth * (textFormula / referenceFormula);
    }

    private DimensionTextShiftSizing? FindSizing(DimensionType dimensionType)
    {
        foreach (DimensionTextWidthStyle style in styles)
        {
            if (style.DimensionType.Id == dimensionType.Id)
            {
                return style.Sizing;
            }
        }

        return null;
    }

    private bool TryReadTypeAppearance(DimensionType dimensionType, out double height, out double textOffset)
    {
        height = 0;
        textOffset = 0;
        Parameter? offset = dimensionType.get_Parameter(BuiltInParameter.TEXT_DIST_TO_LINE);
        Parameter? textSize = dimensionType.get_Parameter(BuiltInParameter.TEXT_SIZE);
        if (offset is null || textSize is null)
        {
            return false;
        }

        height = textSize.AsDouble() * view.Scale;
        if (height <= 0)
        {
            return false;
        }

        textOffset = offset.AsDouble() * view.Scale;
        return true;
    }

    private static string ResolveDisplayText(Dimension dimension, DimensionSegment? segment)
    {
        string text = segment is null
            ? TextOutlineSizing.FormatDisplayText(
                dimension.Above, dimension.Prefix, dimension.ValueString, dimension.Suffix, dimension.Below)
            : TextOutlineSizing.FormatDisplayText(
                segment.Above, segment.Prefix, segment.ValueString, segment.Suffix, segment.Below);
        if (!string.IsNullOrEmpty(text))
        {
            return text;
        }

        double? val = segment?.Value ?? (dimension.Segments.IsEmpty ? dimension.Value : null);
        if (!val.HasValue)
        {
            return ThreeDigitSample;
        }

        double mm = UnitManager.FootToMm(val.Value);
        return Math.Round(mm).ToString();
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

        double alignment = note.BaseDirection.Normalize().DotProduct(XYZ.BasisX);
        return alignment >= 1 - 1e-9;
    }

    private static XYZ CenterFromAnchor(TextNote note, BoundingBoxXYZ box)
    {
        XYZ along = note.BaseDirection;
        XYZ up = note.UpDirection;
        if (along.GetLength() <= 1e-9 || up.GetLength() <= 1e-9)
        {
            return XYZ.Zero;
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

        XYZ midpoint = new(sumX / locals.Length, sumY / locals.Length, coord.Z);
        XYZ delta = midpoint - coord;
        XYZ localOffset = new(delta.DotProduct(alongUnit), delta.DotProduct(upUnit), 0);
        return localOffset;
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
