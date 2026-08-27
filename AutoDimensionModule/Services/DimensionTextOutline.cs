using GeometryUtils;

namespace AutoDimensionModule.Services;

internal readonly record struct TextOutlineSizing(double Width, double Height);

internal readonly record struct PlanElementOutline(TopologyPoint Min, TopologyPoint Max)
{
    internal IReadOnlyList<TopologyPoint> Corners() =>
    [
        Min,
        new TopologyPoint(Max.X, Min.Y),
        Max,
        new TopologyPoint(Min.X, Max.Y),
    ];

    internal bool Intersects(PlanElementOutline other) =>
        Max.X >= other.Min.X && Min.X <= other.Max.X
        && Max.Y >= other.Min.Y && Min.Y <= other.Max.Y;
}

internal readonly record struct TextOutline(TopologyPoint Center, TopologyPoint Along, double Width, double Height)
{
    internal TopologyPoint Axis => Along.IsZeroLength() ? new TopologyPoint(1, 0) : Along.Normalize();

    internal TopologyPoint Perpendicular => new(-Axis.Y, Axis.X);

    internal bool Intersects(TextOutline other)
    {
        IReadOnlyList<TopologyPoint> first = Corners();
        IReadOnlyList<TopologyPoint> second = other.Corners();
        return OverlapsOnAxis(first, second, Axis)
            && OverlapsOnAxis(first, second, Perpendicular)
            && OverlapsOnAxis(first, second, other.Axis)
            && OverlapsOnAxis(first, second, other.Perpendicular);
    }

    internal bool Intersects(PlanElementOutline element)
    {
        IReadOnlyList<TopologyPoint> first = Corners();
        IReadOnlyList<TopologyPoint> second = element.Corners();
        return OverlapsOnAxis(first, second, Axis)
            && OverlapsOnAxis(first, second, Perpendicular)
            && OverlapsOnAxis(first, second, new TopologyPoint(1, 0))
            && OverlapsOnAxis(first, second, new TopologyPoint(0, 1));
    }

    internal IReadOnlyList<TopologyPoint> Corners()
    {
        TopologyPoint along = Axis * (Width / 2);
        TopologyPoint across = Perpendicular * (Height / 2);
        return
        [
            Center + along + across,
            Center + along - across,
            Center - along + across,
            Center - along - across,
        ];
    }

    private static bool OverlapsOnAxis(IReadOnlyList<TopologyPoint> first, IReadOnlyList<TopologyPoint> second, TopologyPoint axis)
    {
        double firstMin = double.PositiveInfinity;
        double firstMax = double.NegativeInfinity;
        double secondMin = double.PositiveInfinity;
        double secondMax = double.NegativeInfinity;

        foreach (TopologyPoint point in first)
        {
            double projection = point.Dot(axis);
            firstMin = Math.Min(firstMin, projection);
            firstMax = Math.Max(firstMax, projection);
        }

        foreach (TopologyPoint point in second)
        {
            double projection = point.Dot(axis);
            secondMin = Math.Min(secondMin, projection);
            secondMax = Math.Max(secondMax, projection);
        }

        return firstMax >= secondMin && secondMax >= firstMin;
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

    internal bool Intersects(TextOutline other) => ToOutline().Intersects(other);

    // AABB обёрнутой полосы — тот же XY, что у нативного Outline на Cut Plane.
    internal bool Intersects(PlanElementOutline element) => ToWorldBox().Intersects(element);

    internal PlanElementOutline ToWorldBox()
    {
        IReadOnlyList<TopologyPoint> corners = ToOutline().Corners();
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

    internal IReadOnlyList<TextOutline> SelectTextObstacles(IReadOnlyList<TextOutline> placed, int chainStartIndex)
    {
        var nearby = new List<TextOutline>();
        for (int i = 0; i < placed.Count; i++)
        {
            TextOutline outline = placed[i];
            if (i >= chainStartIndex || Intersects(outline))
            {
                nearby.Add(outline);
            }
        }

        return nearby;
    }

    private TextOutline ToOutline() => new(Center, Along, AlongLength, PerpendicularLength);
}
