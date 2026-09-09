using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services;

// Габарит эталонного текста в модельных футах. Точка текста размера — низ по середине глифа, рамка растёт от неё вверх.
internal readonly record struct TextGlyphMetrics(double Width, double Height, double BottomOffset = 0)
{
    internal TextOutline CreateProxyOutline(XYZ textPoint, XYZ along)
    {
        XYZ axis = VectorHelper.CanonicalPlanAxis(along);
        XYZ lowerPoint = textPoint - (XYZ.BasisZ.CrossProduct(axis) * BottomOffset);
        return new TextOutline(lowerPoint, axis, Width, Height);
    }
}

internal readonly record struct TextOutline(XYZ TextPoint, XYZ Along, double Width, double Height)
{
    internal XYZ Axis => Along.Normalize();

    // Верх глифа — нормаль к оси в плане: для along = +X это +Y, для along = +Y это −X (текст повёрнут на 90°).
    internal XYZ Up => XYZ.BasisZ.CrossProduct(Axis);

    // Точка вставки — низ по середине, поэтому центр рамки поднят на половину высоты.
    internal XYZ Center => TextPoint + (Up * (Height / 2));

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
