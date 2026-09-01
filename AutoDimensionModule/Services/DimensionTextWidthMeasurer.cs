using Autodesk.Revit.DB;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed class DimensionTextWidthMeasurer(Document doc, View view, IReadOnlyList<DimensionType> dimensionTypes)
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

        EnsureReferenceGlyphs(dimensionTypes);

        double maxWidth = 0;
        double maxHeight = 0;
        double maxClearance = 0;
        foreach (DimensionTextGlyphMetrics metrics in _referenceGlyphs.Values)
        {
            maxWidth = Math.Max(maxWidth, metrics.Width);
            maxHeight = Math.Max(maxHeight, metrics.Height);
            maxClearance = Math.Max(maxClearance, metrics.TextOffset);
        }

        if (maxWidth <= 0 || maxHeight <= 0)
        {
            throw new InvalidOperationException("Не удалось замерить эталон текста «000»: нулевая ширина или высота.");
        }

        var outline = new TextOutlineSizing(maxWidth, maxHeight, maxClearance);
        _referenceOutline = outline;
        return outline;
    }

    internal DimensionTextGlyphMetrics MeasureGlyphMetrics(Dimension dimension, DimensionSegment? segment)
    {
        long typeId = ElementIdHelper.GetRaw(dimension.DimensionType.Id);
        if (!_referenceGlyphs.TryGetValue(typeId, out DimensionTextGlyphMetrics reference))
        {
            throw new InvalidOperationException(
                $"Не удалось замерить эталон текста «000» для типа «{dimension.DimensionType.Name}».");
        }

        string text = ResolveDisplayText(dimension, segment);
        return reference with { Width = text.Length == 0 ? 0 : reference.Width * text.Length / ThreeDigitSample.Length };
    }

    private void EnsureReferenceGlyphs(IEnumerable<DimensionType> types)
    {
        var pending = new List<DimensionType>();
        foreach (DimensionType dimensionType in types)
        {
            long typeId = ElementIdHelper.GetRaw(dimensionType.Id);
            if (_referenceGlyphs.ContainsKey(typeId))
            {
                continue;
            }

            pending.Add(dimensionType);
        }

        if (pending.Count == 0)
        {
            return;
        }

        using var transaction = new SubTransaction(doc);
        if (transaction.Start() != TransactionStatus.Started)
        {
            throw new InvalidOperationException("Не удалось замерить эталон текста «000»: SubTransaction не стартовала.");
        }

        try
        {
            foreach (DimensionType dimensionType in pending)
            {
                StoreReferenceGlyph(dimensionType);
            }
        }
        finally
        {
            if (transaction.GetStatus() == TransactionStatus.Started)
            {
                _ = transaction.RollBack();
            }
        }
    }

    private void StoreReferenceGlyph(DimensionType dimensionType)
    {
        long typeId = ElementIdHelper.GetRaw(dimensionType.Id);
        string typeName = dimensionType.Name;
        if (!TryReadTypeAppearance(dimensionType, out double height, out double textOffset))
        {
            throw new InvalidOperationException(
                $"Не удалось прочитать TEXT_SIZE и TEXT_DIST_TO_LINE типа «{typeName}».");
        }

        (TextNote note, BoundingBoxXYZ box) = CreateReferenceNote(dimensionType);

        double width = note.Width * view.Scale;
        if (width <= 0)
        {
            throw new InvalidOperationException(
                $"TextNote.Width ≤ 0 для типа «{typeName}» (эталон «{ThreeDigitSample}»).");
        }

        _referenceGlyphs[typeId] = new DimensionTextGlyphMetrics(
            width,
            height,
            textOffset,
            CenterFromBottomAnchor(note, box));
    }

    private (TextNote Note, BoundingBoxXYZ Box) CreateReferenceNote(DimensionType dimensionType)
    {
        string typeName = dimensionType.Name;
        TextNoteType? baseType = GetBaseTextNoteType();
        if (baseType is null)
        {
            throw new InvalidOperationException("В документе нет типа TextNote для замера эталона текста «000».");
        }

        var textType = (TextNoteType)baseType.Duplicate($"{TemporaryTextTypePrefix}{Guid.NewGuid():N}");
        if (!CopyTextAppearance(textType, dimensionType))
        {
            throw new InvalidOperationException($"Не удалось скопировать оформление текста типа «{typeName}».");
        }

        var created = TextNote.Create(doc, view.Id, XYZ.Zero, ThreeDigitSample, textType.Id);
        created.HorizontalAlignment = HorizontalTextAlignment.Center;
        created.VerticalAlignment = VerticalTextAlignment.Bottom;
        doc.Regenerate();
        if (!TryAlignBaseDirection(created))
        {
            throw new InvalidOperationException($"Не удалось выровнять TextNote эталона «000» для типа «{typeName}».");
        }

        BoundingBoxXYZ? measuredBox = created.get_BoundingBox(view);
        if (measuredBox is null)
        {
            throw new InvalidOperationException($"Не удалось измерить bbox TextNote для типа «{typeName}».");
        }

        return (created, measuredBox);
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

        height = (textSize.AsDouble() * view.Scale) + (offset.AsDouble() * view.Scale);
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
            var axis = Line.CreateBound(note.Coord, note.Coord + XYZ.BasisZ);
            ElementTransformUtils.RotateElement(doc, note.Id, axis, angle);
            doc.Regenerate();
        }

        double alignment = note.BaseDirection.Normalize().DotProduct(XYZ.BasisX);
        return alignment >= 1 - 1e-9;
    }

    private static XYZ CenterFromBottomAnchor(TextNote note, BoundingBoxXYZ box)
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
            _ = textBoxVisibility.Set(0);
        }

        return anyCopied;
    }
}
