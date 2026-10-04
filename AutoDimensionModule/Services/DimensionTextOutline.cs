using Autodesk.Revit.DB;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;

namespace AutoDimensionModule.Services;

internal static class LabelMetricsExtensions
{
    internal static LabelMetrics ForText(this LabelMetrics metrics, VisibleText text) =>
        metrics with { Width = LabelLayoutConfig.ReferenceWidth(metrics.Width, text, metrics.BottomOffset) };

    internal static TextOutline CreateProxyOutline(this LabelMetrics metrics, XYZ textPoint, XYZ along)
    {
        XYZ axis = VectorHelper.CanonicalPlanAxis(along);
        return new TextOutline(textPoint, axis, metrics.Width, metrics.Height, metrics.BottomOffset) { TextOffset = metrics.TextOffset };
    }
}

// Тесты и старые call site: ширина/высота в порядке W,H; внутри — LabelMetrics (H,W).
internal readonly record struct TextGlyphMetrics(double Width, double Height, double BottomOffset = 0)
{
    internal double TextOffset { get; init; }

    private LabelMetrics Label => new(Height, Width, BottomOffset) { TextOffset = TextOffset };

    internal TextGlyphMetrics ForText(VisibleText text)
    {
        LabelMetrics adapted = Label.ForText(text);
        return new TextGlyphMetrics(adapted.Width, adapted.Height, adapted.BottomOffset) { TextOffset = adapted.TextOffset };
    }

    internal TextOutline CreateProxyOutline(XYZ textPoint, XYZ along) => Label.CreateProxyOutline(textPoint, along);
}

internal readonly record struct TextOutline(XYZ TextPoint, XYZ Along, double Width, double Height, double BottomOffset = 0)
{
    internal double TextOffset { get; init; }

    internal XYZ Axis => Along.Normalize();
    // Верх глифа — нормаль к оси в плане: для along = +X это +Y, для along = +Y это −X (текст повёрнут на 90°).
    internal XYZ Up => XYZ.BasisZ.CrossProduct(Axis);
    internal double GlyphHeight => Height - (2 * BottomOffset);
    internal XYZ Center => TextPoint + (Up * (TextOffset + (GlyphHeight / 2)));

    // Повёрнутая рамка в плане — препятствие раскладки без раздутия до AABB.
    internal LabelQuad ToQuad() => new(new LabelPoint(Center.X, Center.Y), new LabelPoint(Axis.X, Axis.Y), Width / 2, Height / 2);
}
