using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services;

internal readonly record struct DimensionTextGlyphMetrics(double Width, double Height, double TextOffset, XYZ ReferenceCenterFromCoord)
{
    internal TextOutline CreateProxyOutline(XYZ dragPoint, XYZ along)
    {
        XYZ axis = along.IsZeroLength() ? XYZ.BasisX : VectorHelper.CanonicalGridDirection(along);
        XYZ up = XYZ.BasisZ.CrossProduct(axis);
        XYZ alongOffset = axis * ReferenceCenterFromCoord.X;
        // У Dimension.TextPosition поперечная сторона якоря обратна TextNote.Coord.
        XYZ upOffset = up * -ReferenceCenterFromCoord.Y;
        XYZ center = dragPoint + alongOffset + upOffset;
        return new TextOutline(center, axis, Width, Height);
    }
}

internal readonly record struct TextOutline(XYZ Center, XYZ Along, double Width, double Height)
{
    internal XYZ Axis => Along.Normalize();

    // AABB повёрнутого прямоугольника на Cut Plane: |axis| и |perp| = (|x|,|y|) / (|y|,|x|).
    internal Outline ToOutline(double cutZ)
    {
        XYZ axis = Axis;
        double halfWidth = Width / 2;
        double halfHeight = Height / 2;
        double absX = Math.Abs(axis.X);
        double absY = Math.Abs(axis.Y);
        double extentX = (absX * halfWidth) + (absY * halfHeight);
        double extentY = (absY * halfWidth) + (absX * halfHeight);
        double minX = Center.X - extentX;
        double minY = Center.Y - extentY;
        double maxX = Center.X + extentX;
        double maxY = Center.Y + extentY;
        return PlanOutline.FromXy(minX, minY, maxX, maxY, cutZ);
    }
}
