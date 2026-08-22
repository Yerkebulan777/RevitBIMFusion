using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;

namespace ColumnDimensionModule.Services;

/// <summary>Замер модельной ширины текста размера временным текстовым примечанием.</summary>
internal static class TextMeasureService
{
    private const double MmPerFt = 304.8;
    private static readonly ConcurrentDictionary<(ElementId TypeId, int ViewScale, string Text), double> _cache = new();

    /// <summary>Очищает кэш замеров ширины (например, между сессиями образмеривания).</summary>
    public static void ClearCache() => _cache.Clear();

    /// <summary>Измеряет ширину текста в модельных единицах (футах) для указанного типа текста и масштаба вида.</summary>
    public static double MeasureTextWidth(View view, string text, ElementId textTypeId, int viewScale, ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            logger?.LogDebug("Замер ширины текста: строка пуста или состоит из пробелов, возвращён 0.0");
            return 0.0;
        }

        (ElementId textTypeId, int viewScale, string text) key = (textTypeId, viewScale, text);
        if (_cache.TryGetValue(key, out double cachedWidth))
        {
            return cachedWidth;
        }

        double width = CaptureModelWidth(view, text, textTypeId, viewScale, logger);
        _cache[key] = width;
        return width;
    }

    private static double CaptureModelWidth(View view, string text, ElementId textTypeId, int viewScale, ILogger? logger)
    {
        Document doc = view.Document;
        try
        {
            if (doc.IsModifiable)
            {
                using SubTransaction subTransaction = new(doc);
                if (subTransaction.Start() == TransactionStatus.Started)
                {
                    double paperWidthFt = ReadNoteWidth(doc, view, text, textTypeId, logger);
                    _ = subTransaction.RollBack();
                    if (paperWidthFt > 0.0)
                    {
                        double modelWidthFt = paperWidthFt * viewScale;
                        logger?.LogDebug(
                            "Замер ширины текста «{Text}» через TextNote (SubTransaction): бумага {PaperWidth:F3} ft ({PaperWidthMm:F1} мм), модель {ModelWidth:F3} ft ({ModelWidthMm:F0} мм)",
                            text, paperWidthFt, paperWidthFt * MmPerFt, modelWidthFt, modelWidthFt * MmPerFt);
                        return modelWidthFt;
                    }

                    logger?.LogWarning("Замер ширины текста «{Text}» через TextNote вернул ширину <= 0 ({Width:F3} ft), переходим к fallback", text, paperWidthFt);
                }
                else
                {
                    logger?.LogWarning("Замер ширины текста «{Text}»: не удалось запустить SubTransaction", text);
                }
            }
            else
            {
                using Transaction transaction = new(doc, "Измерить ширину текста");
                if (transaction.Start() == TransactionStatus.Started)
                {
                    double paperWidthFt = ReadNoteWidth(doc, view, text, textTypeId, logger);
                    _ = transaction.RollBack();
                    if (paperWidthFt > 0.0)
                    {
                        double modelWidthFt = paperWidthFt * viewScale;
                        logger?.LogDebug(
                            "Замер ширины текста «{Text}» через TextNote (Transaction): бумага {PaperWidth:F3} ft ({PaperWidthMm:F1} мм), модель {ModelWidth:F3} ft ({ModelWidthMm:F0} мм)",
                            text, paperWidthFt, paperWidthFt * MmPerFt, modelWidthFt, modelWidthFt * MmPerFt);
                        return modelWidthFt;
                    }

                    logger?.LogWarning("Замер ширины текста «{Text}» через TextNote вернул ширину <= 0 ({Width:F3} ft), переходим к fallback", text, paperWidthFt);
                }
                else
                {
                    logger?.LogWarning("Замер ширины текста «{Text}»: не удалось запустить Transaction", text);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger?.LogWarning("Сбой при замере ширины текста «{Text}» через TextNote: {Message}. Применяется fallback-расчет", text, ex.Message);
        }

        double fallbackWidth = FallbackEstimateWidth(doc, textTypeId, text, viewScale, logger);
        logger?.LogDebug("Замер ширины текста «{Text}» (Fallback): {Width:F3} ft ({WidthMm:F0} мм)", text, fallbackWidth, fallbackWidth * MmPerFt);
        return fallbackWidth;
    }

    private static double ReadNoteWidth(Document doc, View view, string text, ElementId textTypeId, ILogger? logger)
    {
        var note = TextNote.Create(doc, view.Id, XYZ.Zero, text, textTypeId);
        doc.Regenerate();

        double width = note.Width;
        if (width <= 0.0)
        {
            BoundingBoxXYZ? bbox = note.get_BoundingBox(view);
            if (bbox is not null)
            {
                width = Math.Abs(bbox.Max.X - bbox.Min.X);
            }
            else
            {
                logger?.LogDebug("Текстовое примечание для «{Text}» не вернуло BoundingBox", text);
            }
        }

        return width;
    }

    private static double FallbackEstimateWidth(Document doc, ElementId textTypeId, string text, int viewScale, ILogger? logger)
    {
        double textSizePaperFt = 2.5 / MmPerFt;
        double widthScale = 1.0;

        if (doc.GetElement(textTypeId) is TextNoteType textType)
        {
            Parameter? sizeParam = textType.get_Parameter(BuiltInParameter.TEXT_SIZE);
            if (sizeParam is not null && sizeParam.HasValue)
            {
                textSizePaperFt = sizeParam.AsDouble();
            }

            Parameter? widthScaleParam = textType.get_Parameter(BuiltInParameter.TEXT_WIDTH_SCALE);
            if (widthScaleParam is not null && widthScaleParam.HasValue)
            {
                widthScale = widthScaleParam.AsDouble();
            }
        }
        else
        {
            logger?.LogWarning("Тип текста {TextTypeId} не найден или не является TextNoteType, используются параметры по умолчанию (2.5 мм)", textTypeId);
        }

        return text.Length * (textSizePaperFt * viewScale) * widthScale * 0.6;
    }
}
