using Autodesk.Revit.DB;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;

namespace AutoDimensionModule.Services;

internal readonly record struct TextGlyphMetrics(double Width, double Height, double BottomOffset = 0)
{
    internal double TextOffset { get; init; }

    // WHY: только для эталона FromType: запас BottomOffset добавляется к W.
    internal TextGlyphMetrics ForText(VisibleText text) =>
        new(LabelLayoutConfig.ReferenceWidth(Width, text, BottomOffset), Height, BottomOffset) { TextOffset = TextOffset };

    internal TextOutline CreateProxyOutline(XYZ textPoint, XYZ along)
    {
        XYZ axis = VectorHelper.CanonicalPlanAxis(along);
        return new TextOutline(textPoint, axis, Width, Height, BottomOffset) { TextOffset = TextOffset };
    }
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
