using Autodesk.Revit.DB;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;

namespace AutoDimensionModule.Services;

internal static class LabelMetricsExtensions
{
    internal static LabelMetrics ForText(this LabelMetrics metrics, VisibleText text) =>
        metrics with { Width = LabelLayoutConfig.ReferenceWidth(metrics.Width, text, metrics.SidePad) };

    internal static TextOutline CreateProxyOutline(this LabelMetrics metrics, XYZ textPoint, XYZ along)
    {
        XYZ axis = VectorHelper.CanonicalPlanAxis(along);
        return new TextOutline(textPoint, axis, metrics.Width, metrics.Height, metrics.BottomOffset) { TextOffset = metrics.TextOffset, TopPad = metrics.TopPad };
    }
}

internal readonly record struct TextOutline(XYZ TextPoint, XYZ Along, double Width, double Height, double BottomOffset = 0)
{
    internal ElementId? DimensionId { get; init; }

    internal double TextOffset { get; init; }

    internal double TopPad { get; init; }

    internal XYZ Axis => Along.Normalize();
    // Верх глифа — нормаль к оси в плане: для along = +X это +Y, для along = +Y это −X (текст повёрнут на 90°).
    internal XYZ Up => XYZ.BasisZ.CrossProduct(Axis);
    internal double GlyphHeight => Height - BottomOffset - TopPad;
    internal XYZ Center => TextPoint + (Up * (TextOffset - BottomOffset + (Height / 2)));

    // Повёрнутая рамка в плане — препятствие раскладки без раздутия до AABB.
    internal LabelQuad ToQuad() => new(new LabelPoint(Center.X, Center.Y), new LabelPoint(Axis.X, Axis.Y), Width / 2, Height / 2);
}
