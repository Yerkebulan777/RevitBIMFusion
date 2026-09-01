using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal readonly record struct TextOutlineSizing(double Width, double Height, double Clearance = 0)
{
    internal static string FormatDisplayText(string above, string prefix, string value, string suffix, string below)
    {
        var lines = new List<string>(3);
        if (!string.IsNullOrEmpty(above))
        {
            lines.Add(above);
        }

        string valueLine = string.Concat(prefix, value, suffix);
        if (!string.IsNullOrEmpty(valueLine))
        {
            lines.Add(valueLine);
        }

        if (!string.IsNullOrEmpty(below))
        {
            lines.Add(below);
        }

        return string.Join(Environment.NewLine, lines);
    }
}

internal readonly record struct DimensionTextGlyphMetrics(double Width, double Height, double TextOffset, XYZ? CenterFromBottomAnchor = null)
{
    // TextPosition — низ по центру; CenterFromBottomAnchor — смещение к геометрическому центру рамки h.
    internal TextOutline CreateOutline(TextOutline planned, XYZ textPosition)
        => TextOutline.FromBottomCenter(textPosition, planned.Along, Width, Height, planned.Perpendicular, CenterFromBottomAnchor);
}

internal readonly record struct TextOutline(XYZ Center, XYZ Along, double Width, double Height)
{
    internal XYZ Axis => Along.IsZeroLength() ? XYZ.BasisX : Along.Normalize();

    internal XYZ Perpendicular => XYZ.BasisZ.CrossProduct(Axis);

    internal static TextOutline FromBottomCenter(
        XYZ anchor,
        XYZ along,
        double width,
        double height,
        XYZ? up = null,
        XYZ? offsetFromAnchor = null)
    {
        XYZ axis = along.IsZeroLength() ? XYZ.BasisX : along.Normalize();
        XYZ perpendicular = up is not null && !up.IsZeroLength() ? up.Normalize() : XYZ.BasisZ.CrossProduct(axis);
        XYZ offset = offsetFromAnchor ?? new XYZ(0, height / 2, 0);
        return new TextOutline(
            anchor + (axis * offset.X) + (perpendicular * offset.Y),
            along,
            width,
            height);
    }

    // AABB повёрнутого прямоугольника на Cut Plane: |axis| и |perp| = (|x|,|y|) / (|y|,|x|).
    internal PlanSectionOutline ToSection(double cutZ)
    {
        XYZ axis = Axis;
        double halfWidth = Width / 2;
        double halfHeight = Height / 2;
        double absX = Math.Abs(axis.X);
        double absY = Math.Abs(axis.Y);
        double extentX = (absX * halfWidth) + (absY * halfHeight);
        double extentY = (absY * halfWidth) + (absX * halfHeight);
        return PlanSectionOutline.FromXy(
            Center.X - extentX,
            Center.Y - extentY,
            Center.X + extentX,
            Center.Y + extentY,
            cutZ);
    }
}
