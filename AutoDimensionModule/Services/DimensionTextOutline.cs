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

internal readonly record struct DimensionTextGlyphMetrics(double Width, double Height, double TextOffset, XYZ? CenterFromAnchor = null)
{
    // Эталон в рамке якоря TextPosition: с выноски якорь уже у глифа, на кривой — плюс отступ типа.
    internal TextOutline CreateOutline(TextOutline planned, XYZ dragPoint, bool onCurve)
    {
        XYZ along = planned.Axis;
        XYZ up = planned.Perpendicular;
        XYZ anchor = onCurve
            ? dragPoint + (up * ((Height / 2) + TextOffset))
            : dragPoint;
        XYZ fromAnchor = CenterFromAnchor ?? XYZ.Zero;
        return new TextOutline(
            anchor + (along * fromAnchor.X) + (up * fromAnchor.Y),
            planned.Along,
            Width,
            Height);
    }
}

internal readonly record struct TextOutline(XYZ Center, XYZ Along, double Width, double Height)
{
    internal XYZ Axis => Along.IsZeroLength() ? XYZ.BasisX : Along.Normalize();

    internal XYZ Perpendicular => XYZ.BasisZ.CrossProduct(Axis);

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
