using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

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

            totalWidth += MeasureTextNoteWidth(style);
            count++;
        }

        return count == 0 ? 0 : totalWidth / count;
    }

    private double MeasureTextNoteWidth(DimensionTextWidthStyle style)
    {
        double fallbackWidth = style.Sizing.MeasureWidth(ThreeDigitSample);
        using var transaction = new SubTransaction(doc);
        if (transaction.Start() != TransactionStatus.Started)
        {
            logger?.LogWarning("Не удалось начать под-транзакцию для замера текста типа размера {DimensionTypeId}", style.DimensionType.Id);
            return fallbackWidth;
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
                return fallbackWidth;
            }

            var textType = (TextNoteType)baseType.Duplicate($"RevitBIMFusion DIM measure {Guid.NewGuid():N}");
            CopyTextAppearance(textType, style.DimensionType);

            TextNote note = TextNote.Create(doc, view.Id, XYZ.Zero, ThreeDigitSample, textType.Id);
            doc.Regenerate();

            double width = note.Width * view.Scale;
            if (width > 0)
            {
                logger?.LogDebug(
                    "dimensions text width: type {DimensionTypeId}, three digits {Width:F3} ft",
                    style.DimensionType.Id,
                    width);
                return width;
            }

            logger?.LogWarning("Замер текста типа размера {DimensionTypeId} вернул ширину <= 0", style.DimensionType.Id);
            return fallbackWidth;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger?.LogWarning(ex, "Не удалось измерить текст типа размера {DimensionTypeId}", style.DimensionType.Id);
            return fallbackWidth;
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
