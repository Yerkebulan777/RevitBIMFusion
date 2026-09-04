using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services;

// Габарит эталонного текста в модельных футах. Точка текста размера — центр глифа, рамка строится от неё.
internal readonly record struct TextGlyphMetrics(double Width, double Height)
{
    internal TextOutline CreateProxyOutline(XYZ textPoint, XYZ along) =>
        new(textPoint, VectorHelper.CanonicalPlanAxis(along), Width, Height);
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
