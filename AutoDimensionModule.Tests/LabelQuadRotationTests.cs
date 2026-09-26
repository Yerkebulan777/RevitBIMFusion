using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

// Коллизии рамок при любом наклоне: SAT против площади пересечения многоугольников и поворот всей сцены.
public sealed class LabelQuadRotationTests
{
    public static TheoryData<double> Angles => new() { 0, 7.5, 15, 30, 45, 60, 89.9, 90, 120, 135, 180, 225, 270, 315, 330 };

    [Fact]
    public void IntersectsMatchesPolygonOverlapAtAnyTilt()
    {
        var random = new Random(20260927);
        int compared = 0;
        for (int i = 0; i < 20000; i++)
        {
            LabelQuad first = RandomQuad(random);
            LabelQuad second = RandomQuad(random);
            double depth = Penetration(first, second);
            if (Math.Abs(depth) < 1e-4)
            {
                continue;
            }

            compared++;
            bool overlap = OverlapArea(first, second) > 1e-9;
            Assert.True(overlap == depth > 0, $"пара {i}: area={OverlapArea(first, second)} depth={depth}");
            Assert.Equal(overlap, first.Intersects(second));
            Assert.Equal(overlap, second.Intersects(first));
        }

        Assert.True(compared > 15000);
    }

    [Theory]
    [MemberData(nameof(Angles))]
    public void RotatingBothFramesKeepsTheVerdict(double degrees)
    {
        var random = new Random(7);
        for (int i = 0; i < 2000; i++)
        {
            LabelQuad first = RandomQuad(random);
            LabelQuad second = RandomQuad(random);
            if (Math.Abs(Penetration(first, second)) < 1e-6)
            {
                continue;
            }

            Assert.Equal(first.Intersects(second), Rotate(first, degrees).Intersects(Rotate(second, degrees)));
        }
    }

    [Theory]
    [MemberData(nameof(Angles))]
    public void NeighborsAlongAndAcrossTheLineAtAnyTilt(double degrees)
    {
        var axis = Direction(degrees);
        var up = new LabelPoint(-axis.Y, axis.X);
        var text = new LabelQuad(new LabelPoint(3, -2), axis, 1.5, 0.5);

        Assert.False(text.Intersects(text with { Center = text.Center + (axis * 3.01) }));
        Assert.True(text.Intersects(text with { Center = text.Center + (axis * 2.9) }));
        Assert.False(text.Intersects(text with { Center = text.Center + (up * 1.01) }));
        Assert.True(text.Intersects(text with { Center = text.Center + (up * 0.9) }));
        Assert.False(text.Intersects(text with { Center = text.Center + (axis * 3) }), "касание вдоль — свободно");
    }

    [Theory]
    [MemberData(nameof(Angles))]
    public void TiltedTextAgainstHorizontalAndVerticalWalls(double degrees)
    {
        var text = new LabelQuad(new LabelPoint(0, 0), Direction(degrees), 1.5, 0.5);
        double reachX = text.Bounds.MaxX;
        double reachY = text.Bounds.MaxY;
        var vertical = LabelQuad.FromBox(new LabelBox(reachX + 0.01, -10, reachX + 1, 10));
        var horizontal = LabelQuad.FromBox(new LabelBox(-10, reachY + 0.01, 10, reachY + 1));

        Assert.False(text.Intersects(vertical));
        Assert.False(text.Intersects(horizontal));
        Assert.True(text.Intersects(vertical with { Center = vertical.Center - new LabelPoint(0.05, 0) }));
        Assert.True(text.Intersects(horizontal with { Center = horizontal.Center - new LabelPoint(0, 0.05) }));
    }

    [Theory]
    [MemberData(nameof(Angles))]
    public void LayoutOfRotatedSceneMatchesAxisScene(double degrees)
    {
        (LayoutLabel[] labels, LabelQuad[] walls) = Scene();
        LabelLayoutResult flat = Run(labels, walls);
        LabelLayoutResult tilted = Run(
            [.. labels.Select(label => Rotate(label, degrees))],
            [.. walls.Select(wall => Rotate(wall, degrees))]);

        Assert.Equal(flat.UnresolvedCount, tilted.UnresolvedCount);
        for (int i = 0; i < labels.Length; i++)
        {
            LabelCandidate? expected = flat.Placements[i];
            LabelCandidate? actual = tilted.Placements[i];
            Assert.Equal(expected is null, actual is null);
            if (expected is null || actual is null)
            {
                continue;
            }

            Assert.Equal((expected.Row, expected.Step, expected.Side), (actual.Row, actual.Step, actual.Side));
            Assert.Equal(expected.AlongShift, actual.AlongShift, 6);
        }
    }

    [Theory]
    [MemberData(nameof(Angles))]
    public void PlacedFramesNeverOverlapAtAnyTilt(double degrees)
    {
        (LayoutLabel[] labels, LabelQuad[] walls) = Scene();
        LabelQuad[] tiltedWalls = [.. walls.Select(wall => Rotate(wall, degrees))];
        LabelLayoutResult result = Run([.. labels.Select(label => Rotate(label, degrees))], tiltedWalls);

        LabelCandidate[] placed = [.. result.Placements.OfType<LabelCandidate>()];
        Assert.Contains(placed, candidate => candidate.HasLeader);
        for (int i = 0; i < placed.Length; i++)
        {
            Assert.Equal(Direction(degrees).X, placed[i].Frame.Axis.X, 9);
            if (placed[i].HasLeader)
            {
                Assert.All(tiltedWalls, wall => Assert.False(placed[i].Frame.Intersects(wall)));
            }

            for (int j = i + 1; j < placed.Length; j++)
            {
                Assert.False(LabelGeometry.Conflicts(placed[i], placed[j]), $"{i}×{j} при {degrees}°");
            }
        }
    }

    // Цепочка: длинные, серия коротких и одиночный короткий; стены у линии и над рядами.
    private static (LayoutLabel[] Labels, LabelQuad[] Walls) Scene()
    {
        double[] lengths = [10, 0.7, 0.7, 0.7, 12, 0.6, 9, 0.8, 0.8, 10];
        var labels = new LayoutLabel[lengths.Length];
        double start = 0;
        for (int i = 0; i < lengths.Length; i++)
        {
            double center = start + (lengths[i] / 2);
            start += lengths[i];
            var point = new LabelPoint(center, 0);
            labels[i] = new LayoutLabel(i, 0, i, lengths[i], point, point, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, 0.1, ChainKey: "c", CharCount: 3);
        }

        LabelQuad[] walls =
        [
            LabelQuad.FromBox(new LabelBox(9.5, 1.3, 10.5, 3)),
            LabelQuad.FromBox(new LabelBox(24, -3, 25, -0.3)),
            LabelQuad.FromBox(new LabelBox(35, 2.5, 60, 3)),
        ];
        return (labels, walls);
    }

    private static LabelLayoutResult Run(LayoutLabel[] labels, LabelQuad[] walls) =>
        LabelBatchLayout.Run(labels, Enumerable.Repeat<IReadOnlyList<LabelQuad>>(walls, labels.Length).ToArray());

    private static LabelQuad RandomQuad(Random random) =>
        new(
            new LabelPoint(random.NextDouble() * 6, random.NextDouble() * 6),
            random.Next(4) == 0 ? AxisOnly(random) : Direction(random.NextDouble() * 360),
            0.2 + (random.NextDouble() * 2.5),
            0.1 + (random.NextDouble() * 1.2));

    // Точно осевые (0° / 90°) — четверть выборки, чтобы смешивать горизонталь, вертикаль и наклон.
    private static LabelPoint AxisOnly(Random random) => random.Next(2) == 0 ? new LabelPoint(1, 0) : new LabelPoint(0, 1);

    private static LabelPoint Direction(double degrees)
    {
        double radians = degrees * Math.PI / 180;
        return new LabelPoint(Math.Cos(radians), Math.Sin(radians));
    }

    private static LabelPoint Rotate(LabelPoint point, double degrees)
    {
        LabelPoint d = Direction(degrees);
        return new LabelPoint((point.X * d.X) - (point.Y * d.Y), (point.X * d.Y) + (point.Y * d.X));
    }

    private static LabelQuad Rotate(LabelQuad quad, double degrees) =>
        quad with { Center = Rotate(quad.Center, degrees), Axis = Rotate(quad.Axis, degrees) };

    private static LayoutLabel Rotate(LayoutLabel label, double degrees) =>
        label with
        {
            Origin = Rotate(label.Origin, degrees),
            DefaultPosition = Rotate(label.DefaultPosition, degrees),
            Along = Rotate(label.Along, degrees),
            Normal = Rotate(label.Normal, degrees),
        };

    // Минимальное перекрытие проекций по четырём осям: > 0 — пересечение, < 0 — зазор.
    private static double Penetration(LabelQuad first, LabelQuad second)
    {
        double depth = double.PositiveInfinity;
        foreach (LabelPoint axis in new[] { first.Axis, first.Up, second.Axis, second.Up })
        {
            (double minA, double maxA) = Project(Corners(first), axis);
            (double minB, double maxB) = Project(Corners(second), axis);
            depth = Math.Min(depth, Math.Min(maxA, maxB) - Math.Max(minA, minB));
        }

        return depth;
    }

    private static (double Min, double Max) Project(LabelPoint[] corners, LabelPoint axis)
    {
        double[] values = [.. corners.Select(corner => corner.Dot(axis))];
        return (values.Min(), values.Max());
    }

    private static LabelPoint[] Corners(LabelQuad quad)
    {
        LabelPoint w = quad.Axis * quad.HalfWidth;
        LabelPoint h = quad.Up * quad.HalfHeight;
        return [quad.Center - w - h, quad.Center + w - h, quad.Center + w + h, quad.Center - w + h];
    }

    // Независимый эталон: площадь пересечения (Сазерленд — Ходжмен), без SAT.
    private static double OverlapArea(LabelQuad first, LabelQuad second)
    {
        List<LabelPoint> polygon = [.. Corners(first)];
        LabelPoint[] clip = Corners(second);
        for (int e = 0; e < clip.Length && polygon.Count > 0; e++)
        {
            LabelPoint a = clip[e];
            LabelPoint b = clip[(e + 1) % clip.Length];
            var input = polygon;
            polygon = [];
            for (int i = 0; i < input.Count; i++)
            {
                LabelPoint current = input[i];
                LabelPoint previous = input[(i + input.Count - 1) % input.Count];
                bool currentIn = Cross(a, b, current) >= 0;
                bool previousIn = Cross(a, b, previous) >= 0;
                if (currentIn != previousIn)
                {
                    polygon.Add(Cut(a, b, previous, current));
                }

                if (currentIn)
                {
                    polygon.Add(current);
                }
            }
        }

        double area = 0;
        for (int i = 0; i < polygon.Count; i++)
        {
            LabelPoint p = polygon[i];
            LabelPoint q = polygon[(i + 1) % polygon.Count];
            area += (p.X * q.Y) - (q.X * p.Y);
        }

        return Math.Abs(area) / 2;
    }

    private static double Cross(LabelPoint a, LabelPoint b, LabelPoint p) => ((b.X - a.X) * (p.Y - a.Y)) - ((b.Y - a.Y) * (p.X - a.X));

    private static LabelPoint Cut(LabelPoint a, LabelPoint b, LabelPoint p, LabelPoint q)
    {
        double t = Cross(a, b, p) / (Cross(a, b, p) - Cross(a, b, q));
        return p + ((q - p) * t);
    }
}
