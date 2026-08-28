using GeometryUtils;

namespace AutoDimensionModule.Services;

internal readonly record struct TextOutlineSizing(double Width, double Height, double Clearance = 0);

internal static class DimensionTextDisplayText
{
    internal static string Format(string above, string prefix, string value, string suffix, string below)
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
    double Width, double Height, double TextOffset, TopologyPoint CenterFromAnchor = default)
{
    // Эталон в рамке якоря TextPosition: с выноски якорь уже у глифа, на кривой — плюс отступ типа.
    internal TextOutline CreateOutline(TextOutline planned, TopologyPoint dragPoint, bool onCurve)
    {
        TopologyPoint along = planned.Axis;
        TopologyPoint up = planned.Perpendicular;
        TopologyPoint anchor = onCurve
            ? dragPoint + (up * ((Height / 2) + TextOffset))
            : dragPoint;
        return new TextOutline(
            anchor + (along * CenterFromAnchor.X) + (up * CenterFromAnchor.Y),
            planned.Along,
            Width,
            Height);
    }
}

internal readonly record struct PlanElementOutline(TopologyPoint Min, TopologyPoint Max)
{
    internal static PlanElementOutline FromCorners(IReadOnlyList<TopologyPoint> corners)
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

        return new PlanElementOutline(new TopologyPoint(minX, minY), new TopologyPoint(maxX, maxY));
    }

    // Tes-linked XY нативного Autodesk.Revit.DB.Outline.Intersects: касание = коллизия.
    internal bool Intersects(PlanElementOutline other) =>
        Max.X >= other.Min.X && Min.X <= other.Max.X
        && Max.Y >= other.Min.Y && Min.Y <= other.Max.Y;
}

internal readonly record struct TextOutline(TopologyPoint Center, TopologyPoint Along, double Width, double Height)
{
    internal TopologyPoint Axis => Along.IsZeroLength() ? new TopologyPoint(1, 0) : Along.Normalize();

    internal TopologyPoint Perpendicular => new(-Axis.Y, Axis.X);

    internal TextOutline WithCenter(TopologyPoint center) => this with { Center = center };

    internal TextOutline WithGlyphCenter(TopologyPoint dragPoint, TopologyPoint normal, double offset)
    {
        TopologyPoint direction = normal.IsZeroLength() ? Perpendicular : normal.Normalize();
        return WithCenter(dragPoint + (direction * offset));
    }

    internal bool Intersects(TextOutline other) => ToWorldBox().Intersects(other.ToWorldBox());

    internal bool Intersects(PlanElementOutline element) => ToWorldBox().Intersects(element);

    internal PlanElementOutline To2DBoundingBox() => new(
        new TopologyPoint(Center.X - (Width / 2), Center.Y - (Height / 2)),
        new TopologyPoint(Center.X + (Width / 2), Center.Y + (Height / 2)));

    // AABB повёрнутого прямоугольника: |axis| и |perp| = (|x|,|y|) / (|y|,|x|).
    internal PlanElementOutline ToWorldBox()
    {
        TopologyPoint axis = Axis;
        double halfWidth = Width / 2;
        double halfHeight = Height / 2;
        double absX = Math.Abs(axis.X);
        double absY = Math.Abs(axis.Y);
        double extentX = (absX * halfWidth) + (absY * halfHeight);
        double extentY = (absY * halfWidth) + (absX * halfHeight);
        return new PlanElementOutline(
            new TopologyPoint(Center.X - extentX, Center.Y - extentY),
            new TopologyPoint(Center.X + extentX, Center.Y + extentY));
    }

    internal IReadOnlyList<TopologyPoint> Corners()
    {
        TopologyPoint along = Axis * (Width / 2);
        TopologyPoint across = Perpendicular * (Height / 2);
        return
        [
            Center + along + across,
            Center + along - across,
            Center - along - across,
            Center - along + across,
        ];
    }
}

internal readonly record struct DimensionTextSearchArea(TopologyPoint Center, TopologyPoint Along, double AlongLength, double PerpendicularLength)
{
    internal static DimensionTextSearchArea FromLine(TopologyPoint start, TopologyPoint end, double alongMargin, double perpendicularMargin)
    {
        TopologyPoint delta = end - start;
        TopologyPoint along = delta.IsZeroLength() ? new TopologyPoint(1, 0) : delta.Normalize();
        return new DimensionTextSearchArea((start + end) * 0.5, along, delta.Length + (alongMargin * 2), perpendicularMargin * 2);
    }

    internal bool Intersects(TextOutline other) => ToWorldBox().Intersects(other.ToWorldBox());

    internal bool Intersects(PlanElementOutline element) => ToWorldBox().Intersects(element);

    internal PlanElementOutline ToWorldBox() => ToOutline().ToWorldBox();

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
