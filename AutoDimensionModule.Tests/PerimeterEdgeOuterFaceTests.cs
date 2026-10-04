using AutoDimensionModule.Services;
using GeometryUtils;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class PerimeterEdgeOuterFaceTests
{
    private const double MinWidth = 0.15;
    private const double MaxPerp = 2.0;
    private static double MinLength => UnitManager.MmToFoot(1000);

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

    // Центроид одного ребра — его середина: fallback всегда даёт plus (здесь — внутрь).
    // Ось лежит в штампе стены, проба в пол-толщины сетку не видит; шаги по ячейке — видят.
    [Fact]
    public void FloodGridResolvesOutwardBeyondTheWallStamp()
    {
        double cell = UnitManager.MmToFoot(100);
        const double half = 0.2;
        GridFloodFill grid = GridFloodFill.Build(new XYZ(0, 0, 0), new XYZ(10, 10, 0), cell, UnitManager.MmToFoot(1000));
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

    // Z × (+X) = +Y. Наружу −Y — ShiftToward разворачивает нормаль сдвига наружу здания.
    [Fact]
    public void ShiftTowardFlipsWhenFormalNormalPointsInward()
    {
        XYZ outward = VectorHelper.ShiftToward(new XYZ(1, 0, 0), new XYZ(0, -1, 0));

        Assert.Equal(0, outward.X, 9);
        Assert.Equal(-1, outward.Y, 9);
    }

    // Z × (+Y) = -X. Наружу -X — формальная нормаль остаётся.
    [Fact]
    public void ShiftTowardKeepsFormalNormalWhenItPointsOutward()
    {
        XYZ outward = VectorHelper.ShiftToward(new XYZ(0, 1, 0), new XYZ(-1, 0, 0));

        Assert.Equal(-1, outward.X, 9);
        Assert.Equal(0, outward.Y, 9);
    }

    // Нет решения «наружу» — формальный Z × direction, вектор не обнуляется.
    [Fact]
    public void ShiftTowardWithoutHintKeepsFormalNormal()
    {
        XYZ outward = VectorHelper.ShiftToward(new XYZ(1, 0, 0), XYZ.Zero);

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

    // Пирог: тонкая обшивка, утеплитель и несущая — все Id стороны; поперечная, дальняя
    // и касающаяся только торца — нет. Грань по-прежнему задаёт утеплитель, не обшивка.
    [Fact]
    public void LayerIdsCollectEveryParallelLayerOfTheFacadePack()
    {
        WallContourEdge edge = HorizontalEdge(0, 10, y: 0);
        WallContourSourceSegment core = HorizontalWall(1, 0, 10, y: 0, width: 0.8);
        WallContourSourceSegment insulation = HorizontalWall(2, 0, 10, y: 0.65, width: 0.5);
        WallContourSourceSegment cladding = HorizontalWall(3, 0, 10, y: 0.95, width: 0.05);
        WallContourSourceSegment farAway = HorizontalWall(4, 0, 10, y: 5, width: 0.4);
        WallContourSourceSegment cross = new(5, new XYZ(0, 0, 0), new XYZ(0, 5, 0), new XYZ(0, 1, 0), 0.4);
        WallContourSourceSegment touching = HorizontalWall(6, 10, 14, y: 0, width: 0.4);

        PerimeterEdgeOuterFace.OuterEdge shifted = Apply(edge, core, insulation, cladding, farAway, cross, touching);

        Assert.Equal([1L, 2L, 3L], shifted.LayerIds.OrderBy(static id => id));
        Assert.Equal(0.9, shifted.Edge.Start.Y, 3);
    }

    // Несущая ≥ 200 мм: утеплитель снаружи берётся, стены внутри здания за ней — нет.
    [Fact]
    public void LayerIdsSkipWallsBehindTheBearingWall()
    {
        WallContourEdge edge = HorizontalEdge(0, 10, y: 0);
        WallContourSourceSegment bearing = HorizontalWall(1, 0, 10, y: 0, width: 0.7);
        WallContourSourceSegment insulation = HorizontalWall(2, 0, 10, y: 0.5, width: 0.2);
        WallContourSourceSegment inner = HorizontalWall(3, 0, 10, y: -0.9, width: 0.4);

        PerimeterEdgeOuterFace.OuterEdge shifted = Apply(edge, bearing, insulation, inner);

        Assert.Equal([1L, 2L], shifted.LayerIds.OrderBy(static id => id));
    }

    private static WallContourEdge Shift(WallContourEdge edge, params WallContourSourceSegment[] walls) =>
        Apply(edge, walls).Edge;

    private static PerimeterEdgeOuterFace.OuterEdge Apply(WallContourEdge edge, params WallContourSourceSegment[] walls) =>
        Assert.Single(PerimeterEdgeOuterFace.Apply([edge], walls, floodGrid: null, MaxPerp, minTurnSin: 0.5, MinWidth, MinLength));

    private static WallContourEdge HorizontalEdge(double x0, double x1, double y) =>
        new(new XYZ(x0, y, 0), new XYZ(x1, y, 0), WallContourEdgeKind.Wall, 1, new XYZ(1, 0, 0));

    private static WallContourSourceSegment HorizontalWall(long id, double x0, double x1, double y, double width) =>
        new(id, new XYZ(x0, y, 0), new XYZ(x1, y, 0), new XYZ(1, 0, 0), width);
}
