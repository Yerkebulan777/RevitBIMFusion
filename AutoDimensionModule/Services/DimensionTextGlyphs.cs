using Autodesk.Revit.DB;
using AutoDimensionModule.Services.TextLayout;

namespace AutoDimensionModule.Services;

internal static class DimensionTextGlyphs
{
    internal static TextGlyphMetrics FromType(DimensionType dimensionType, int viewScale, int charCount = 0)
    {
        double glyphHeight = (dimensionType.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? 0) * viewScale;
        Parameter widthParameter = dimensionType.get_Parameter(BuiltInParameter.TEXT_WIDTH_SCALE)
            ?? throw new InvalidOperationException($"Не читается TEXT_WIDTH_SCALE у типа размера «{dimensionType.Name}».");
        try
        {
            LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight, widthParameter.AsDouble(), charCount);
            return new TextGlyphMetrics(metrics.Width, metrics.Height, metrics.BottomOffset)
            {
                TextOffset = glyphHeight * LabelLayoutConfig.TextLineGapHeightFactor,
            };
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException($"{ex.Message.TrimEnd('.')} у типа размера «{dimensionType.Name}».", ex);
        }
    }
}
