using System.Linq;
using AutoDimensionModule.Services;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

// Чистый порядок расстановки (DimensionPlacer.Plan) — без Revit API.
// Контракт: периметр по длине убыванию, затем горизонтальные комнаты (|X| >= |Y|),
// затем вертикальные, внутри каждой группы — по длине убыванию.
public class DimensionPlacerTests
{
    private static DimensionPlacementLine Line(int sourceIndex, double dx, double dy, double length) =>
        new(
            new TopologyPoint(dx, dy),
            length,
            new DimensionTextShiftSizing(1, 0),
            sourceIndex);

    [Fact]
    public void PerimeterOrderedByLengthDescending()
    {
        var perimeter = new[] { Line(0, 1, 0, 50), Line(1, 1, 0, 100) };

        IReadOnlyList<DimensionPlacementLine> ordered = DimensionPlacer.Plan(perimeter, []);

        Assert.Equal(new[] { 1, 0 }, ordered.Select(static p => p.SourceIndex));
    }

    [Fact]
    public void RoomsHorizontalBeforeVerticalThenLengthDescending()
    {
        var rooms = new[]
        {
            Line(0, 0, 1, 20), // вертикальная, длина 20
            Line(1, 1, 0, 30), // горизонтальная, длина 30
            Line(2, 1, 0, 70), // горизонтальная, длина 70
        };

        IReadOnlyList<DimensionPlacementLine> ordered = DimensionPlacer.Plan([], rooms);

        Assert.Equal(new[] { 2, 1, 0 }, ordered.Select(static p => p.SourceIndex));
    }

    [Fact]
    public void FullOrderPerimeterThenRooms()
    {
        var perimeter = new[] { Line(0, 1, 0, 10), Line(1, 1, 0, 40) };
        var rooms = new[]
        {
            Line(2, 0, 1, 5),  // вертикальная
            Line(3, 1, 0, 100), // горизонтальная
        };

        IReadOnlyList<DimensionPlacementLine> ordered = DimensionPlacer.Plan(perimeter, rooms);

        Assert.Equal(new[] { 1, 0, 3, 2 }, ordered.Select(static p => p.SourceIndex));
    }

    [Fact]
    public void EmptyInputsYieldEmptyOrder()
    {
        IReadOnlyList<DimensionPlacementLine> ordered = DimensionPlacer.Plan([], []);

        Assert.Empty(ordered);
    }
}
