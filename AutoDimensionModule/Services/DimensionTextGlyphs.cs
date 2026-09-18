using Autodesk.Revit.DB;
using AutoDimensionModule.Services.TextLayout;

namespace AutoDimensionModule.Services;

internal static class DimensionTextGlyphs
{
    internal static TextGlyphMetrics FromType(DimensionType dimensionType, int viewScale)
    {
        double glyphHeight = (dimensionType.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? 0) * viewScale;
        Parameter offsetParameter = dimensionType.get_Parameter(BuiltInParameter.TEXT_DIST_TO_LINE)
            ?? throw new InvalidOperationException($"Не читается TEXT_DIST_TO_LINE у типа размера «{dimensionType.Name}».");
        Parameter widthParameter = dimensionType.get_Parameter(BuiltInParameter.TEXT_WIDTH_SCALE)
            ?? throw new InvalidOperationException($"Не читается TEXT_WIDTH_SCALE у типа размера «{dimensionType.Name}».");
        try
        {
            LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight, widthParameter.AsDouble());
            return new TextGlyphMetrics(metrics.Width, metrics.Height)
            {
                TextOffset = LabelLayoutConfig.GlyphBottomFromDragPoint(offsetParameter.AsDouble() * viewScale, glyphHeight),
            };
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException($"{ex.Message.TrimEnd('.')} у типа размера «{dimensionType.Name}».", ex);
        }
    }
}
