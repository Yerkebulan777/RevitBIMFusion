using Autodesk.Revit.DB;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed class DimensionTextWidthMeasurer(Document doc, View view)
{
    private readonly record struct ReferenceTextBox(double Width, double Height, XYZ CenterFromCoord, double UpSign);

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

    // Единая ширина глифа на прогон: эталон «000» плюс половина цифры на запас.
    private const double SampleDigits = 3.5;

    private TextNoteType? _baseTextNoteType;
    private bool _baseTextNoteTypeResolved;
    private readonly Dictionary<long, DimensionTextGlyphMetrics> _referenceGlyphs = [];

    internal DimensionTextGlyphMetrics ResolveGlyphMetrics(Dimension dimension)
    {
        DimensionType dimensionType = dimension.DimensionType;

        // Кэш пополняется лениво; порядок вызовов не влияет на результат.
        EnsureReferenceGlyphs([dimensionType,]);

        return _referenceGlyphs[ElementIdHelper.GetRaw(dimensionType.Id)];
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
        string typeName = dimensionType.Name;

        if (!TryReadTypeAppearance(dimensionType, out _, out double textOffset))
        {
            throw new InvalidOperationException($"Не читаются TEXT_SIZE / TEXT_DIST_TO_LINE у типа «{typeName}».");
        }

        (TextNote note, BoundingBoxXYZ box) = CreateReferenceNote(dimensionType);

        ReferenceTextBox referenceBox = MeasureReferenceBox(note, box);
        double width = referenceBox.Width * SampleDigits / ThreeDigitSample.Length;

        if (width <= 0 || referenceBox.Height <= 0)
        {
            throw new InvalidOperationException($"TextNote bbox ≤ 0 для типа «{typeName}» (эталон «{ThreeDigitSample}»).");
        }

        _referenceGlyphs[ElementIdHelper.GetRaw(dimensionType.Id)] = new DimensionTextGlyphMetrics(
            width,
            referenceBox.Height,
            textOffset,
            referenceBox.CenterFromCoord,
            referenceBox.UpSign);
    }

    private (TextNote Note, BoundingBoxXYZ Box) CreateReferenceNote(DimensionType dimensionType)
    {
        TextNoteType? baseType = GetBaseTextNoteType();

        if (baseType is not null)
        {
            var textType = (TextNoteType)baseType.Duplicate($"{TemporaryTextTypePrefix}{Guid.NewGuid():N}");

            if (CopyTextAppearance(textType, dimensionType))
            {
                var created = TextNote.Create(doc, view.Id, XYZ.Zero, ThreeDigitSample, textType.Id);
                created.HorizontalAlignment = HorizontalTextAlignment.Center;
                created.VerticalAlignment = VerticalTextAlignment.Top;
                created.Coord = XYZ.Zero;
                doc.Regenerate();

                if (TryAlignBaseDirection(created))
                {
                    created.Coord = XYZ.Zero;
                    doc.Regenerate();
                    BoundingBoxXYZ? box = created.get_BoundingBox(view);
                    if (box is not null)
                    {
                        return (created, box);
                    }
                }
            }
        }

        throw new InvalidOperationException("В документе нет типа TextNote для замера эталона текста «000».");
    }

    private bool TryReadTypeAppearance(DimensionType dimensionType, out double height, out double offset)
    {
        height = 0;
        offset = 0;

        Parameter? textSize = dimensionType.get_Parameter(BuiltInParameter.TEXT_SIZE);
        Parameter? textDistance = dimensionType.get_Parameter(BuiltInParameter.TEXT_DIST_TO_LINE);
        
        if (textDistance is not null && textSize is not null)
        {
            height = textSize.AsDouble() * view.Scale;
            offset = textDistance.AsDouble() * view.Scale;

            if (height > 0)
            {
                return true;
            }
        }

        return false;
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

    private static ReferenceTextBox MeasureReferenceBox(TextNote note, BoundingBoxXYZ box)
    {
        XYZ along = note.BaseDirection.Normalize();
        XYZ up = note.UpDirection.Normalize();
        XYZ min = box.Min;
        XYZ max = box.Max;
        XYZ[] localCorners =
        [
            new XYZ(min.X, min.Y, min.Z),
            new XYZ(max.X, min.Y, min.Z),
            new XYZ(min.X, max.Y, min.Z),
            new XYZ(max.X, max.Y, min.Z),
        ];

        double minAlong = double.PositiveInfinity;
        double maxAlong = double.NegativeInfinity;
        double minUp = double.PositiveInfinity;
        double maxUp = double.NegativeInfinity;
        double sumX = 0;
        double sumY = 0;
        foreach (XYZ localCorner in localCorners)
        {
            XYZ corner = box.Transform.OfPoint(localCorner);
            double alongProjection = corner.DotProduct(along);
            double upProjection = corner.DotProduct(up);
            minAlong = Math.Min(minAlong, alongProjection);
            maxAlong = Math.Max(maxAlong, alongProjection);
            minUp = Math.Min(minUp, upProjection);
            maxUp = Math.Max(maxUp, upProjection);
            sumX += corner.X;
            sumY += corner.Y;
        }

        double centerX = sumX / localCorners.Length;
        double centerY = sumY / localCorners.Length;
        XYZ center = new XYZ(centerX, centerY, note.Coord.Z);
        XYZ centerDelta = center - note.Coord;
        double centerAlong = centerDelta.DotProduct(along);
        double centerUp = centerDelta.DotProduct(up);
        XYZ centerFromCoord = new XYZ(centerAlong, centerUp, 0);
        double upSign = up.DotProduct(XYZ.BasisZ.CrossProduct(along));
        double width = maxAlong - minAlong;
        double height = maxUp - minUp;
        return new ReferenceTextBox(width, height, centerFromCoord, upSign);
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

            bool set = sourceParameter.StorageType switch
            {
                StorageType.String when sourceParameter.AsString() is { } text => targetParameter.Set(text),
                StorageType.Double => targetParameter.Set(sourceParameter.AsDouble()),
                StorageType.Integer => targetParameter.Set(sourceParameter.AsInteger()),
                _ => false,
            };

            if (set)
            {
                anyCopied = true;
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
