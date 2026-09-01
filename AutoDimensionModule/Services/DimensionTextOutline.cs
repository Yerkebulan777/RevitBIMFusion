using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal readonly record struct TextOutlineSizing(double Width, double Height, double Clearance = 0);

internal readonly record struct DimensionTextGlyphMetrics(double Width, double Height, double TextOffset);

internal readonly record struct TextOutline(XYZ Center, XYZ Along, double Width, double Height)
{
    internal XYZ Axis => Along.Normalize();

    internal static TextOutline FromBottomCenter(XYZ anchor, XYZ along, double width, double height, XYZ? up = null)
    {
        XYZ axis = along.IsZeroLength() ? XYZ.BasisX : along.Normalize();
        XYZ fallbackPerpendicular = XYZ.BasisZ.CrossProduct(axis);
        XYZ perpendicular = up is not null && !up.IsZeroLength() ? up.Normalize() : fallbackPerpendicular;
        double halfHeight = height / 2;
        XYZ center = anchor + (perpendicular * halfHeight);
        return new TextOutline(center, along, width, height);
    }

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
