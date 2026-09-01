using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal readonly record struct TextOutlineSizing(double Width, double Height, double Clearance = 0);

internal readonly record struct DimensionTextGlyphMetrics(double Width, double Height, double TextOffset);

internal readonly record struct TextOutline(XYZ Center, XYZ Along, double Width, double Height)
{
    internal XYZ Axis => Along.Normalize();

    internal XYZ Perpendicular => XYZ.BasisZ.CrossProduct(Axis);

    internal static TextOutline FromBottomCenter(XYZ anchor, XYZ along, double width, double height, XYZ? up = null)
    {
        XYZ axis = along.IsZeroLength() ? XYZ.BasisX : along.Normalize();
        XYZ perpendicular = up is not null && !up.IsZeroLength() ? up.Normalize() : XYZ.BasisZ.CrossProduct(axis);
        XYZ center = anchor + (perpendicular * (height / 2));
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
        return PlanOutline.FromXy(
            Center.X - extentX,
            Center.Y - extentY,
            Center.X + extentX,
            Center.Y + extentY,
            cutZ);
    }
}
