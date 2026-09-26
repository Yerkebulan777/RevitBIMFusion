using Autodesk.Revit.DB;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;

namespace AutoDimensionModule.Services;

internal readonly record struct TextGlyphMetrics(double Width, double Height, double BottomOffset = 0)
{
    internal double TextOffset { get; init; }

    internal LabelShiftSteps ShiftSteps { get; } = LabelLayoutConfig.CreateShiftSteps(Width, Height);

    // WHY: не `with` — ShiftSteps считается из Width при создании. BottomOffset = 0,05·TEXT_SIZE — тот же запас спереди и сзади.
    internal TextGlyphMetrics ForText(VisibleText text) =>
        new((Width * LabelLayoutConfig.SampleChars(text) / LabelLayoutConfig.SampleCharCount) + (2 * BottomOffset), Height, BottomOffset) { TextOffset = TextOffset };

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

    // AABB повёрнутого прямоугольника на Cut Plane: |axis| и |perp| = (|x|,|y|) / (|y|,|x|).
    internal Outline ToOutline(double cutZ)
    {
        XYZ axis = Axis;
        XYZ center = Center;
        double halfWidth = Width / 2;
        double halfHeight = Height / 2;
        double absX = Math.Abs(axis.X);
        double absY = Math.Abs(axis.Y);
        double extentX = (absX * halfWidth) + (absY * halfHeight);
        double extentY = (absY * halfWidth) + (absX * halfHeight);
        double minX = center.X - extentX;
        double minY = center.Y - extentY;
        double maxX = center.X + extentX;
        double maxY = center.Y + extentY;
        return PlanOutline.FromXy(minX, minY, maxX, maxY, cutZ);
    }
}
