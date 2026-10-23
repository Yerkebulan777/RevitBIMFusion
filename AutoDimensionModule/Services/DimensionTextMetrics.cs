using Autodesk.Revit.DB;
using AutoDimensionModule.Services.TextLayout;

namespace AutoDimensionModule.Services;

internal sealed class DimensionTextMetrics(int viewScale)
{
    private readonly Dictionary<ElementId, LabelMetrics> _types = [];

    internal LabelMetrics GetForType(DimensionType type)
    {
        if (_types.TryGetValue(type.Id, out LabelMetrics cached))
        {
            return cached;
        }

        LabelMetrics metrics = ReadFromDimensionType(type, viewScale);
        _types.Add(type.Id, metrics);
        return metrics;
    }

    internal static LabelMetrics ReadFromDimensionType(DimensionType dimensionType, int viewScale)
    {
        double glyphHeight = (dimensionType.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? 0) * viewScale;
        Parameter widthParameter = dimensionType.get_Parameter(BuiltInParameter.TEXT_WIDTH_SCALE)
            ?? throw new InvalidOperationException($"Не читается TEXT_WIDTH_SCALE у типа размера «{dimensionType.Name}».");
        double typeOffset = (dimensionType.get_Parameter(BuiltInParameter.TEXT_DIST_TO_LINE)?.AsDouble() ?? 0) * viewScale;
        try
        {
            LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight, widthParameter.AsDouble(), typeOffset);
            return metrics with { GlyphLift = glyphHeight * LabelLayoutConfig.GlyphLiftHeightFactor };
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException($"{ex.Message.TrimEnd('.')} у типа размера «{dimensionType.Name}».", ex);
        }
    }
}
