using GeometryUtils;
using Xunit;

namespace GeometryUtils.Tests;

public sealed class WallContourArrangementCloserTests
{
    private const double MaxExtension = 1500.0;
    private const double Tolerance = 1e-9;
    private const double MinTurnSin = 0.5;

    private static WallContourSourceSegment Seg(
        long id, double x1, double y1, double x2, double y2, double dx, double dy) =>
        new(id, new TopologyPoint(x1, y1), new TopologyPoint(x2, y2), new TopologyPoint(dx, dy));

    /// <summary>Прямоугольник 4×3 м — arrangement сам даёт замкнутое кольцо из 4 рёбер.</summary>
    [Fact]
    public void TryClose_FourAxisRectangle_ReturnsClosedRing()
    {
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 4000, 0, 1, 0),
            Seg(2, 4000, 0, 4000, 3000, 0, 1),
            Seg(3, 4000, 3000, 0, 3000, -1, 0),
            Seg(4, 0, 3000, 0, 0, 0, -1)
        ];

        WallContourBuildResult? result = WallContourArrangementCloser.TryClose(
            segments, MaxExtension, Tolerance, MinTurnSin);

        Assert.NotNull(result);
        Assert.Null(result!.FailureReason);
        Assert.Empty(result.Hangs);
        Assert.Equal(4, result.Edges.Count);
        Assert.All(result.Edges, e => Assert.Equal(WallContourEdgeKind.Wall, e.Kind));
    }

    /// <summary>
    /// ЮЗ угол: tip↔tip ≈ 1697 &gt; ray, но пересечение (0,0) в пределах ray-удлинения (1200) обеих осей.
    /// Close часто тоже закроет conjugacy — здесь проверяем именно TryClose.
    /// </summary>
    [Fact]
    public void TryClose_CornerTipsFarEuclid_IntersectionInRayBands_Closes()
    {
        // tip bottom (1200,0) ↔ tip left (0,1200): sqrt(2)*1200≈1697 > 1500; hit (0,0) along=1200.
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 1200, 0, 4000, 0, 1, 0),
            Seg(2, 4000, 0, 4000, 3000, 0, 1),
            Seg(3, 4000, 3000, 0, 3000, -1, 0),
            Seg(4, 0, 3000, 0, 1200, 0, -1)
        ];

        WallContourBuildResult? result = WallContourArrangementCloser.TryClose(
            segments, MaxExtension, Tolerance, MinTurnSin);

        Assert.NotNull(result);
        Assert.Null(result!.FailureReason);
        Assert.Empty(result.Hangs);
        Assert.True(result.Edges.Count >= 4);
    }

    /// <summary>Пересечение угла требует удлинение &gt; ray → null.</summary>
    [Fact]
    public void TryClose_IntersectionBeyondRay_ReturnsNull()
    {
        // tip (2000,0) и (0,2000): along=2000 > 1500 до (0,0).
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 2000, 0, 4000, 0, 1, 0),
            Seg(2, 4000, 0, 4000, 3000, 0, 1),
            Seg(3, 4000, 3000, 0, 3000, -1, 0),
            Seg(4, 0, 3000, 0, 2000, 0, -1)
        ];

        WallContourBuildResult? result = WallContourArrangementCloser.TryClose(
            segments, MaxExtension, Tolerance, MinTurnSin);

        Assert.Null(result);
    }

    /// <summary>T-стык внутрь нижней оси не должен стать единственным «кольцом» из spur.</summary>
    [Fact]
    public void TryClose_TJunctionInterior_OuterIgnoresSpurAsRing()
    {
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 6000, 0, 1, 0),
            Seg(2, 3000, 0, 3000, 2000, 0, 1),
            Seg(3, 0, 0, 0, 2000, 0, 1),
            Seg(4, 0, 2000, 6000, 2000, 1, 0),
            Seg(5, 6000, 2000, 6000, 0, 0, -1)
        ];

        WallContourBuildResult? result = WallContourArrangementCloser.TryClose(
            segments, MaxExtension, Tolerance, MinTurnSin);

        // Либо null, либо замкнутый outer без SourceId=2 как единственной стороны «дыры».
        if (result is null)
        {
            return;
        }

        Assert.Null(result.FailureReason);
        Assert.DoesNotContain(result.Edges, e => e.SourceId == 2 && result.Edges.Count == 1);
        // Spur 2 может появиться как короткое ребро внутрь — не должно быть единственным циклом.
        Assert.True(result.Edges.Count >= 4);
        Assert.Contains(result.Edges, e => e.SourceId == 1);
    }

    /// <summary>Три хорды «дуги» + две фасадные оси — один outer при пересечениях в ray.</summary>
    [Fact]
    public void TryClose_ThreeArcChordsPlusFacades_OneOuterCycle()
    {
        // Нижняя «дуга» тремя хордами approx; левая/правая вертикали до верхнего ригеля.
        List<WallContourSourceSegment> segments =
        [
            Seg(10, 0, 500, 1000, 0, 1, -0.5),
            Seg(10, 1000, 0, 2000, 0, 1, 0),
            Seg(10, 2000, 0, 3000, 500, 1, 0.5),
            Seg(2, 3000, 500, 3000, 3000, 0, 1),
            Seg(3, 3000, 3000, 0, 3000, -1, 0),
            Seg(4, 0, 3000, 0, 500, 0, -1)
        ];

        WallContourBuildResult? result = WallContourArrangementCloser.TryClose(
            segments, MaxExtension, Tolerance, MinTurnSin);

        Assert.NotNull(result);
        Assert.Null(result!.FailureReason);
        Assert.Empty(result.Hangs);
        Assert.True(result.Edges.Count >= 4);
    }

    /// <summary>Из leftmost-вершины max Atan2 выбирает внешний цикл; min Atan2 замкнул бы внутренний треугольник.</summary>
    [Fact]
    public void TryClose_ThreeArcChords_FirstStepUsesMaximumAngleForOuterCycle()
    {
        List<WallContourSourceSegment> segments =
        [
            Seg(10, 0, 500, 1000, 0, 1, -0.5),
            Seg(10, 1000, 0, 2000, 0, 1, 0),
            Seg(10, 2000, 0, 3000, 500, 1, 0.5),
            Seg(2, 3000, 500, 3000, 3000, 0, 1),
            Seg(3, 3000, 3000, 0, 3000, -1, 0),
            Seg(4, 0, 3000, 0, 500, 0, -1)
        ];

        WallContourBuildResult? result = WallContourArrangementCloser.TryClose(
            segments, MaxExtension, Tolerance, MinTurnSin);

        Assert.NotNull(result);
        Assert.True(result!.Edges.Count >= 4);
        Assert.Contains(result.Edges, edge =>
            edge.Start.DistanceTo(new TopologyPoint(0, 3000)) <= Tolerance
            || edge.End.DistanceTo(new TopologyPoint(0, 3000)) <= Tolerance);
    }
}
