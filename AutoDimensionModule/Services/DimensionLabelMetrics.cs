using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal sealed class DimensionLabelMetrics(int _viewScale)
{
    private readonly Dictionary<ElementId, TextGlyphMetrics> _types = [];

    internal TextGlyphMetrics Resolve(Dimension dimension, DimensionSegment? segment)
    {
        // Целевой proxy не зависит от ValueString/Prefix/Suffix/Above/Below — только тип и масштаб.
        _ = segment;
        DimensionType type = dimension.DimensionType;
        if (_types.TryGetValue(type.Id, out TextGlyphMetrics cached))
        {
            return cached;
        }

        TextGlyphMetrics metrics = DimensionTextGlyphs.Resolve(type, _viewScale);
        _types.Add(type.Id, metrics);
        return metrics;
    }
}
