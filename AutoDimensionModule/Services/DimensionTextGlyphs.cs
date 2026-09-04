using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

// Габарит размерного текста по TEXT_SIZE типа: без временного TextNote, правки документа и транзакции.
internal static class DimensionTextGlyphs
{
    // Эталон — 3 символа («000»); фактический текст пролёта не читается.
    private const int SampleCharCount = 3;

    // Среднее отношение ширины символа к его высоте.
    private const double FontAspectRatio = 0.75;

    // Запас над и под строкой — доля высоты глифа, поэтому пропорция рамки не зависит от масштаба вида.
    private const double ClearanceRatio = 0.4;

    internal static TextGlyphMetrics Resolve(DimensionType dimensionType, int viewScale)
    {
        // TEXT_SIZE задан в «бумажных» футах — переводим в модельные.
        double glyphHeight = (dimensionType.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? 0) * viewScale;

        return glyphHeight > 0
            ? new TextGlyphMetrics(SampleCharCount * glyphHeight * FontAspectRatio, glyphHeight * (1 + (ClearanceRatio * 2)))
            : throw new InvalidOperationException($"Не читается TEXT_SIZE (или ≤ 0) у типа размера «{dimensionType.Name}».");
    }
}
