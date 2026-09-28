using AutoDimensionModule.Services;
using GeometryUtils;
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

        WallContourEdge shifted = Assert.Single(PerimeterEdgeOuterFace.Apply(
            [edge],
            [cladding, core],
            floodGrid: null,
            MaxPerp,
            minTurnSin: 0.5,
            MinWidth,
            MinLength));

        Assert.Equal(0.2, shifted.Start.Y, 3);
        Assert.Equal(0.2, shifted.End.Y, 3);
    }

    [Fact]
    public void OutermostWallWinsOverLongerInnerWall()
    {
        WallContourEdge edge = HorizontalEdge(0, 10, y: 0);
        WallContourSourceSegment innerLong = HorizontalWall(1, 0, 10, y: 0, width: 0.4);
        WallContourSourceSegment outerShort = HorizontalWall(2, 0, 4, y: 1, width: 0.4);

        WallContourEdge shifted = Assert.Single(PerimeterEdgeOuterFace.Apply(
            [edge],
            [innerLong, outerShort],
            floodGrid: null,
            MaxPerp,
            minTurnSin: 0.5,
            MinWidth,
            MinLength));

        Assert.Equal(1.2, shifted.Start.Y, 3);
        Assert.Equal(1.2, shifted.End.Y, 3);
    }

    [Fact]
    public void OuterWallShorterThanMinLengthYieldsToLongerWall()
    {
        WallContourEdge edge = HorizontalEdge(0, 10, y: 0);
        WallContourSourceSegment innerLong = HorizontalWall(1, 0, 10, y: 0, width: 0.4);
        WallContourSourceSegment outerStub = HorizontalWall(2, 0, 2, y: 1, width: 0.4);

        WallContourEdge shifted = Assert.Single(PerimeterEdgeOuterFace.Apply(
            [edge],
            [innerLong, outerStub],
            floodGrid: null,
            MaxPerp,
            minTurnSin: 0.5,
            MinWidth,
            MinLength));

        Assert.Equal(0.2, shifted.Start.Y, 3);
    }

    [Fact]
    public void AllWallsShorterThanMinLengthTakeTheLongest()
    {
        WallContourEdge edge = HorizontalEdge(0, 3, y: 0);
        WallContourSourceSegment inner = HorizontalWall(1, 0, 3, y: 0, width: 0.4);
        WallContourSourceSegment outer = HorizontalWall(2, 0, 2, y: 1, width: 0.4);

        WallContourEdge shifted = Assert.Single(PerimeterEdgeOuterFace.Apply(
            [edge],
            [inner, outer],
            floodGrid: null,
            MaxPerp,
            minTurnSin: 0.5,
            MinWidth,
            MinLength));

        Assert.Equal(0.2, shifted.Start.Y, 3);
    }

    [Fact]
    public void WallTouchingOnlyTheEdgeTipDoesNotSetTheFace()
    {
        WallContourEdge edge = HorizontalEdge(0, 10, y: 0);
        WallContourSourceSegment own = HorizontalWall(1, 0, 10, y: 0, width: 0.4);
        WallContourSourceSegment nextStep = HorizontalWall(2, 10, 14, y: 1, width: 0.4);

        WallContourEdge shifted = Assert.Single(PerimeterEdgeOuterFace.Apply(
            [edge],
            [own, nextStep],
            floodGrid: null,
            MaxPerp,
            minTurnSin: 0.5,
            MinWidth,
            MinLength));

        Assert.Equal(0.2, shifted.Start.Y, 3);
    }

    [Fact]
    public void ParallelLayersTakeTheFurtherOuterFace()
    {
        WallContourEdge edge = HorizontalEdge(0, 10, y: 0);
        WallContourSourceSegment inner = HorizontalWall(1, 0, 10, y: 0, width: 0.2);
        WallContourSourceSegment outer = HorizontalWall(2, 0, 10, y: 0.5, width: 0.2);

        WallContourEdge shifted = Assert.Single(PerimeterEdgeOuterFace.Apply(
            [edge],
            [inner, outer],
            floodGrid: null,
            MaxPerp,
            minTurnSin: 0.5,
            MinWidth,
            MinLength));

        Assert.Equal(0.6, shifted.Start.Y, 3);
    }

    private static WallContourEdge HorizontalEdge(double x0, double x1, double y) =>
        new(new XYZ(x0, y, 0), new XYZ(x1, y, 0), WallContourEdgeKind.Wall, 1, new XYZ(1, 0, 0));

    private static WallContourSourceSegment HorizontalWall(long id, double x0, double x1, double y, double width) =>
        new(id, new XYZ(x0, y, 0), new XYZ(x1, y, 0), new XYZ(1, 0, 0), width);
}
