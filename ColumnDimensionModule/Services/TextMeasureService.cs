using System.Collections.Concurrent;
using Autodesk.Revit.DB;

namespace ColumnDimensionModule.Services;

/// <summary>Замер модельной ширины текста размера временным текстовым примечанием.</summary>
internal static class TextMeasureService
{
    private static readonly ConcurrentDictionary<(ElementId TypeId, int ViewScale, string Text), double> _cache = new();

    /// <summary>Очищает кэш замеров ширины (например, между сессиями образмеривания).</summary>
    public static void ClearCache() => _cache.Clear();

    /// <summary>Измеряет ширину текста в модельных единицах (футах) для указанного типа текста и масштаба вида.</summary>
    public static double MeasureTextWidth(Document doc, View view, string text, ElementId textTypeId, int viewScale)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0.0;
        }

        var key = (textTypeId, viewScale, text);
        if (_cache.TryGetValue(key, out double cachedWidth))
        {
            return cachedWidth;
        }

        double width = CaptureModelWidth(doc, view, text, textTypeId, viewScale);
        _cache[key] = width;
        return width;
    }

    private static double CaptureModelWidth(Document doc, View view, string text, ElementId textTypeId, int viewScale)
    {
        try
        {
            if (doc.IsModifiable)
            {
                using SubTransaction subTransaction = new(doc);
                if (subTransaction.Start() == TransactionStatus.Started)
                {
                    double width = ReadNoteWidth(doc, view, text, textTypeId);
                    _ = subTransaction.RollBack();
                    if (width > 0.0)
                    {
                        return width;
                    }
                }
            }
            else
            {
                using Transaction transaction = new(doc, "Измерить ширину текста");
                if (transaction.Start() == TransactionStatus.Started)
                {
                    double width = ReadNoteWidth(doc, view, text, textTypeId);
                    _ = transaction.RollBack();
                    if (width > 0.0)
                    {
                        return width;
                    }
                }
            }
        }
        catch
        {
            // Fallback при сбоях Revit API
        }

        return FallbackEstimateWidth(doc, textTypeId, text, viewScale);
    }

    private static double ReadNoteWidth(Document doc, View view, string text, ElementId textTypeId)
    {
        TextNote note = TextNote.Create(doc, view.Id, XYZ.Zero, text, textTypeId);
        doc.Regenerate();

        double width = note.Width;
        if (width <= 0.0)
        {
            BoundingBoxXYZ? bbox = note.get_BoundingBox(view);
            if (bbox is not null)
            {
                width = Math.Abs(bbox.Max.X - bbox.Min.X);
            }
        }

        return width;
    }

    private static double FallbackEstimateWidth(Document doc, ElementId textTypeId, string text, int viewScale)
    {
        double textSizePaperFt = 2.5 / 304.8;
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

        return text.Length * (textSizePaperFt * viewScale) * widthScale * 0.6;
    }
}
