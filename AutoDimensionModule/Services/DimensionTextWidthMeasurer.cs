using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal readonly record struct DimensionTextWidthStyle(DimensionType DimensionType, DimensionTextShiftSizing Sizing);

internal sealed class DimensionTextWidthMeasurer(Document doc, View view, IReadOnlyList<DimensionTextWidthStyle> styles, ILogger? logger)
{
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

    private double? _threeDigitWidth;
    private TextOutlineSizing? _referenceOutline;

    internal double MeasureWidth(string? valueString, DimensionTextShiftSizing sizing)
    {
        double estimatedWidth = sizing.MeasureWidth(valueString);
        if (!DimensionTextWidthPolicy.IsThreeDigitNumber(valueString))
        {
            return estimatedWidth;
        }

        return DimensionTextWidthPolicy.Resolve(
            valueString,
            estimatedWidth,
            _threeDigitWidth ??= MeasureThreeDigitWidth());
    }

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

            double width = TryMeasureTextNoteWidth(style, ThreeDigitSample, out double measured)
                ? measured + (style.Sizing.ClearanceFt * 2)
                : style.Sizing.MeasureWidth(ThreeDigitSample);
            maxWidth = Math.Max(maxWidth, width);
            maxHeight = Math.Max(maxHeight, style.Sizing.TextHeightFt);
            maxClearance = Math.Max(maxClearance, style.Sizing.ClearanceFt);
        }

        var outline = new TextOutlineSizing(maxWidth, maxHeight);
        _referenceOutline = outline;
        logger?.LogDebug(
            "dimensions text outline: sample {Sample}, width {WidthMm} mm, height {HeightMm} mm, clearance {ClearanceMm} mm",
            ThreeDigitSample,
            UnitManager.FootToMm(outline.Width),
            UnitManager.FootToMm(outline.Height),
            UnitManager.FootToMm(maxClearance));
        return outline;
    }

    private double MeasureThreeDigitWidth()
    {
        double totalWidth = 0;
        int count = 0;
        var measuredTypeIds = new HashSet<ElementId>();

        foreach (DimensionTextWidthStyle style in styles)
        {
            if (!measuredTypeIds.Add(style.DimensionType.Id))
            {
                continue;
            }

            totalWidth += TryMeasureTextNoteWidth(style, ThreeDigitSample, out double measured)
                ? measured
                : style.Sizing.MeasureWidth(ThreeDigitSample);
            count++;
        }

        return count == 0 ? 0 : totalWidth / count;
    }

    private bool TryMeasureTextNoteWidth(DimensionTextWidthStyle style, string sample, out double width)
    {
        width = 0;
        using var transaction = new SubTransaction(doc);
        if (transaction.Start() != TransactionStatus.Started)
        {
            logger?.LogWarning("Не удалось начать под-транзакцию для замера текста типа размера {DimensionTypeId}", style.DimensionType.Id);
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
                logger?.LogWarning("Не найден тип текста для замера текста типа размера {DimensionTypeId}", style.DimensionType.Id);
                return false;
            }

            var textType = (TextNoteType)baseType.Duplicate($"RevitBIMFusion DIM measure {Guid.NewGuid():N}");
            CopyTextAppearance(textType, style.DimensionType);

            TextNote note = TextNote.Create(doc, view.Id, XYZ.Zero, sample, textType.Id);
            doc.Regenerate();

            width = note.Width * view.Scale;
            if (width > 0)
            {
                logger?.LogDebug(
                    "dimensions text width: type {DimensionTypeId}, sample {Sample}, width {Width:F3} ft",
                    style.DimensionType.Id,
                    sample,
                    width);
                return true;
            }

            logger?.LogWarning("Замер текста типа размера {DimensionTypeId} вернул ширину <= 0", style.DimensionType.Id);
            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger?.LogWarning(ex, "Не удалось измерить текст типа размера {DimensionTypeId}", style.DimensionType.Id);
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
