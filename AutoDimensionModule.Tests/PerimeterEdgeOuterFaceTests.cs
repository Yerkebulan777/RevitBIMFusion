using AutoDimensionModule.Services;
using GeometryUtils;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class PerimeterEdgeOuterFaceTests
{
    private const double MinWidth = 0.15;
    private const double MaxPerp = 2.0;
    private const double MinLength = 1000 / 304.8;

    [Fact]
    public void ThinCladdingDoesNotSetTheFace()
    {
        WallContourEdge edge = HorizontalEdge(0, 10, y: 0);
        WallContourSourceSegment cladding = HorizontalWall(1, 0, 12, y: 0.4, width: 0.05);
        WallContourSourceSegment core = HorizontalWall(2, 0, 8, y: 0, width: 0.4);

        WallContourEdge shifted = Shift(edge, cladding, core);

        Assert.Equal(0.2, shifted.Start.Y, 3);
        Assert.Equal(0.2, shifted.End.Y, 3);
    }

    // Центроид одной стороны — её середина: fallback всегда даёт plus (здесь — внутрь).
    // Ось лежит в штампе стены, проба в пол-толщины сетку не видит; шаги по ячейке — видят.
    [Fact]
    public void FloodGridResolvesOutwardBeyondTheWallStamp()
    {
        const double cell = 100 / 304.8;
        const double half = 0.2;
        GridFloodFill grid = GridFloodFill.Build(new XYZ(0, 0, 0), new XYZ(10, 10, 0), cell, 1000 / 304.8);
        grid.MarkRectOccupied(new XYZ(0, 0, 0), new XYZ(10, 0, 0), half);
        grid.MarkRectOccupied(new XYZ(10, 0, 0), new XYZ(10, 10, 0), half);
        grid.MarkRectOccupied(new XYZ(10, 10, 0), new XYZ(0, 10, 0), half);
        grid.MarkRectOccupied(new XYZ(0, 10, 0), new XYZ(0, 0, 0), half);
        grid.RunFloodFill();

        WallContourEdge edge = HorizontalEdge(0, 10, y: 0);
        WallContourSourceSegment wall = HorizontalWall(1, 0, 10, y: 0, width: half * 2);

        PerimeterEdgeOuterFace.OuterEdge shifted = Assert.Single(
            PerimeterEdgeOuterFace.Apply([edge], [wall], grid, MaxPerp, minTurnSin: 0.5, MinWidth, MinLength));

        Assert.Equal(-0.2, shifted.Edge.Start.Y, 3);
        Assert.Equal(-0.2, shifted.Edge.End.Y, 3);
        Assert.Equal(-1, shifted.Outward.Y, 3);
    }

    // Z × (+X) = +Y. Наружу -Y — Perpendicular разворачивается наружу здания.
    [Fact]
    public void OutwardNormalFlipsWhenFormalNormalPointsInward()
    {
        XYZ outward = PerimeterEdgeOuterFace.OutwardNormal(new XYZ(1, 0, 0), new XYZ(0, -1, 0));

        Assert.Equal(0, outward.X, 9);
        Assert.Equal(-1, outward.Y, 9);
    }

    // Z × (+Y) = -X. Наружу -X — формальная нормаль остаётся.
    [Fact]
    public void OutwardNormalKeepsFormalNormalWhenItPointsOutward()
    {
        XYZ outward = PerimeterEdgeOuterFace.OutwardNormal(new XYZ(0, 1, 0), new XYZ(-1, 0, 0));

        Assert.Equal(-1, outward.X, 9);
        Assert.Equal(0, outward.Y, 9);
    }

    // Нет решения «наружу» — формальный Z × direction, вектор не обнуляется.
    [Fact]
    public void OutwardNormalWithoutOutwardIsFormalNormal()
    {
        XYZ outward = PerimeterEdgeOuterFace.OutwardNormal(new XYZ(1, 0, 0), XYZ.Zero);

        Assert.Equal(0, outward.X, 9);
        Assert.Equal(1, outward.Y, 9);
    }

    [Fact]
    public void OutermostWallWinsOverLongerInnerWall()
    {
        WallContourEdge edge = HorizontalEdge(0, 10, y: 0);
        WallContourSourceSegment innerLong = HorizontalWall(1, 0, 10, y: 0, width: 0.4);
        WallContourSourceSegment outerShort = HorizontalWall(2, 0, 4, y: 1, width: 0.4);

        WallContourEdge shifted = Shift(edge, innerLong, outerShort);

        Assert.Equal(1.2, shifted.Start.Y, 3);
        Assert.Equal(1.2, shifted.End.Y, 3);
    }

    [Fact]
    public void OuterWallShorterThanMinLengthYieldsToLongerWall()
    {
        WallContourEdge edge = HorizontalEdge(0, 10, y: 0);
        WallContourSourceSegment innerLong = HorizontalWall(1, 0, 10, y: 0, width: 0.4);
        WallContourSourceSegment outerStub = HorizontalWall(2, 0, 2, y: 1, width: 0.4);

        WallContourEdge shifted = Shift(edge, innerLong, outerStub);

        Assert.Equal(0.2, shifted.Start.Y, 3);
    }

    [Fact]
    public void AllWallsShorterThanMinLengthTakeTheLongest()
    {
        WallContourEdge edge = HorizontalEdge(0, 3, y: 0);
        WallContourSourceSegment inner = HorizontalWall(1, 0, 3, y: 0, width: 0.4);
        WallContourSourceSegment outer = HorizontalWall(2, 0, 2, y: 1, width: 0.4);

        WallContourEdge shifted = Shift(edge, inner, outer);

        Assert.Equal(0.2, shifted.Start.Y, 3);
    }

    [Fact]
    public void WallTouchingOnlyTheEdgeTipDoesNotSetTheFace()
    {
        WallContourEdge edge = HorizontalEdge(0, 10, y: 0);
        WallContourSourceSegment own = HorizontalWall(1, 0, 10, y: 0, width: 0.4);
        WallContourSourceSegment nextStep = HorizontalWall(2, 10, 14, y: 1, width: 0.4);

        WallContourEdge shifted = Shift(edge, own, nextStep);

        Assert.Equal(0.2, shifted.Start.Y, 3);
    }

    [Fact]
    public void ParallelLayersTakeTheFurtherOuterFace()
    {
        WallContourEdge edge = HorizontalEdge(0, 10, y: 0);
        WallContourSourceSegment inner = HorizontalWall(1, 0, 10, y: 0, width: 0.2);
        WallContourSourceSegment outer = HorizontalWall(2, 0, 10, y: 0.5, width: 0.2);

        WallContourEdge shifted = Shift(edge, inner, outer);

        Assert.Equal(0.6, shifted.Start.Y, 3);
    }

    private static WallContourEdge Shift(WallContourEdge edge, params WallContourSourceSegment[] walls) =>
        Assert.Single(PerimeterEdgeOuterFace.Apply([edge], walls, floodGrid: null, MaxPerp, minTurnSin: 0.5, MinWidth, MinLength)).Edge;

    private static WallContourEdge HorizontalEdge(double x0, double x1, double y) =>
        new(new XYZ(x0, y, 0), new XYZ(x1, y, 0), WallContourEdgeKind.Wall, 1, new XYZ(1, 0, 0));

    private static WallContourSourceSegment HorizontalWall(long id, double x0, double x1, double y, double width) =>
        new(id, new XYZ(x0, y, 0), new XYZ(x1, y, 0), new XYZ(1, 0, 0), width);
}
