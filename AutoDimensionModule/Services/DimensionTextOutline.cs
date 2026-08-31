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

internal readonly record struct DimensionTextGlyphMetrics(
    double Width, double Height, double TextOffset, XYZ? CenterFromAnchor = null)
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

internal readonly record struct PlanElementOutline(XYZ Min, XYZ Max)
{
    internal static PlanElementOutline FromCorners(IReadOnlyList<XYZ> corners)
    {
        double minX = corners[0].X;
        double maxX = corners[0].X;
        double minY = corners[0].Y;
        double maxY = corners[0].Y;
        for (int i = 1; i < corners.Count; i++)
        {
            minX = Math.Min(minX, corners[i].X);
            maxX = Math.Max(maxX, corners[i].X);
            minY = Math.Min(minY, corners[i].Y);
            maxY = Math.Max(maxY, corners[i].Y);
        }

        XYZ min = new(minX, minY, 0);
        XYZ max = new(maxX, maxY, 0);
        return new PlanElementOutline(min, max);
    }

    // Tes-linked XY нативного Autodesk.Revit.DB.Outline.Intersects: касание = коллизия.
    internal bool Intersects(PlanElementOutline other) =>
        Max.X >= other.Min.X && Min.X <= other.Max.X
        && Max.Y >= other.Min.Y && Min.Y <= other.Max.Y;
}

internal readonly record struct TextOutline(XYZ Center, XYZ Along, double Width, double Height)
{
    internal XYZ Axis => Along.IsZeroLength() ? XYZ.BasisX : Along.Normalize();

    internal XYZ Perpendicular => XYZ.BasisZ.CrossProduct(Axis);

    internal TextOutline WithCenter(XYZ center) => this with { Center = center };

    internal TextOutline WithGlyphCenter(XYZ dragPoint, XYZ normal, double offset)
    {
        XYZ direction = normal.IsZeroLength() ? Perpendicular : normal.Normalize();
        return WithCenter(dragPoint + (direction * offset));
    }

    internal bool Intersects(TextOutline other)
    {
        PlanElementOutline self = ToWorldBox();
        PlanElementOutline peer = other.ToWorldBox();
        return self.Intersects(peer);
    }

    internal bool Intersects(PlanElementOutline element)
    {
        PlanElementOutline self = ToWorldBox();
        return self.Intersects(element);
    }

    // AABB повёрнутого прямоугольника: |axis| и |perp| = (|x|,|y|) / (|y|,|x|).
    internal PlanElementOutline ToWorldBox()
    {
        XYZ axis = Axis;
        double halfWidth = Width / 2;
        double halfHeight = Height / 2;
        double absX = Math.Abs(axis.X);
        double absY = Math.Abs(axis.Y);
        double extentX = (absX * halfWidth) + (absY * halfHeight);
        double extentY = (absY * halfWidth) + (absX * halfHeight);
        XYZ min = new(Center.X - extentX, Center.Y - extentY, 0);
        XYZ max = new(Center.X + extentX, Center.Y + extentY, 0);
        return new PlanElementOutline(min, max);
    }

    internal IReadOnlyList<XYZ> Corners()
    {
        XYZ along = Axis * (Width / 2);
        XYZ across = Perpendicular * (Height / 2);
        return
        [
            Center + along + across,
            Center + along - across,
            Center - along - across,
            Center - along + across,
        ];
    }
}

internal readonly record struct DimensionTextSearchArea(XYZ Center, XYZ Along, double AlongLength, double PerpendicularLength)
{
    internal static DimensionTextSearchArea FromLine(XYZ start, XYZ end, double alongMargin, double perpendicularMargin)
    {
        XYZ delta = end - start;
        XYZ along = delta.IsZeroLength() ? XYZ.BasisX : delta.Normalize();
        XYZ center = (start + end) * 0.5;
        double alongLength = delta.GetLength() + (alongMargin * 2);
        return new DimensionTextSearchArea(center, along, alongLength, perpendicularMargin * 2);
    }

    internal bool Intersects(TextOutline other)
    {
        PlanElementOutline self = ToWorldBox();
        PlanElementOutline peer = other.ToWorldBox();
        return self.Intersects(peer);
    }

    internal bool Intersects(PlanElementOutline element)
    {
        PlanElementOutline self = ToWorldBox();
        return self.Intersects(element);
    }

    internal PlanElementOutline ToWorldBox()
    {
        TextOutline outline = ToOutline();
        return outline.ToWorldBox();
    }

    internal IReadOnlyList<TextOutline> SelectTextObstacles(IReadOnlyList<TextOutline> placed, int chainStartIndex)
    {
        List<TextOutline> nearby = CollectForeignTextObstacles(placed, chainStartIndex);
        for (int i = chainStartIndex; i < placed.Count; i++)
        {
            nearby.Add(placed[i]);
        }

        return nearby;
    }

    internal List<TextOutline> CollectForeignTextObstacles(IReadOnlyList<TextOutline> placed, int chainStartIndex)
    {
        var nearby = new List<TextOutline>();
        int limit = Math.Min(chainStartIndex, placed.Count);
        for (int i = 0; i < limit; i++)
        {
            TextOutline outline = placed[i];
            if (Intersects(outline))
            {
                nearby.Add(outline);
            }
        }

        return nearby;
    }

    private TextOutline ToOutline() => new(Center, Along, AlongLength, PerpendicularLength);
}
