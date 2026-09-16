using Autodesk.Revit.DB;
using AutoDimensionModule.Services.TextLayout;

namespace AutoDimensionModule.Services;

internal static class DimensionTextGlyphs
{
    internal static TextGlyphMetrics Resolve(DimensionType dimensionType, int viewScale)
    {
        double glyphHeight = (dimensionType.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? 0) * viewScale;
        try
        {
            LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight, viewScale);
            return new TextGlyphMetrics(metrics.ProxyWidth, metrics.ProxyHeight, metrics.BottomOffset);
        }
        catch (InvalidOperationException)
        {
            throw new InvalidOperationException($"Не читается TEXT_SIZE (или ≤ 0) у типа размера «{dimensionType.Name}».");
        }
    }
}
