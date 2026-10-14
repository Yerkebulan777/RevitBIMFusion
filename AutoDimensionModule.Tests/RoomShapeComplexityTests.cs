using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RoomShapeComplexityTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.37, 1000000)]
    [InlineData(1.1, -1000000)]
    public void RectangleIsSimpleRegardlessOfRotationTranslationAndWinding(double angle, double origin)
    {
        XYZ[] polygon = Transform([new(0, 0, 0), new(20, 0, 0), new(20, 2, 0), new(10, 2, 0), new(0, 2, 0), new(0, 0, 0)], angle, origin);
        Assert.Equal(0, RoomShapeComplexity.From([polygon]), 8);
        Assert.Equal(0, RoomShapeComplexity.From([Enumerable.Reverse(polygon).ToArray()]), 8);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.7)]
    public void LShapeMeasuresMissingQuarter(double angle)
    {
        XYZ[] polygon = Transform([new(0, 0, 0), new(4, 0, 0), new(4, 2, 0), new(2, 2, 0), new(2, 4, 0), new(0, 4, 0)], angle, 1000000);
        Assert.Equal(0.25, RoomShapeComplexity.From([polygon]), 8);
    }

    [Fact]
    public void HoleUsesSameContoursAndDoesNotDependOnLoopOrder()
    {
        XYZ[] outer = [new(0, 0, 0), new(4, 0, 0), new(4, 4, 0), new(0, 4, 0)];
        XYZ[] hole = [new(1, 1, 0), new(3, 1, 0), new(3, 3, 0), new(1, 3, 0)];
        Assert.Equal(0.25, RoomShapeComplexity.From([hole, outer]), 8);
    }

    [Fact]
    public void TessellatedCircleIsNotRectangle()
    {
        XYZ[] polygon = Enumerable.Range(0, 360)
            .Select(index => new XYZ(Math.Cos(index * Math.PI / 180), Math.Sin(index * Math.PI / 180), 0)).ToArray();
        Assert.InRange(RoomShapeComplexity.From([polygon]), 0.214, 0.216);
    }

    [Fact]
    public void DegenerateContourDoesNotTriggerCorrection()
    {
        Assert.Equal(0, RoomShapeComplexity.From([]));
        Assert.Equal(0, RoomShapeComplexity.From([[new(0, 0, 0), new(1, 0, 0), new(2, 0, 0)]]));
    }

    [Theory]
    [InlineData(5, 1500, 0.25, 0)]
    [InlineData(5.01, 1499, 0.25, 0)]
    [InlineData(5.01, 1500, 0.049, 0)]
    [InlineData(5.01, 1500, 0.05, 100)]
    [InlineData(5.01, 1501, 0.25, 100)]
    [InlineData(20, int.MaxValue, 0.25, 0)]
    public void ShapeCorrectionRequiresAreaGapAndComplexity(double area, int gap, double complexity, double expected)
    {
        Assert.Equal(expected, DimensionThresholds.ResolveRoomOffsetShapeCorrectionMm(area, gap, complexity));
    }

    private static XYZ[] Transform(XYZ[] points, double angle, double origin)
        => points.Select(point => new XYZ(origin + point.X * Math.Cos(angle) - point.Y * Math.Sin(angle),
            origin + point.X * Math.Sin(angle) + point.Y * Math.Cos(angle), 0)).ToArray();
}

