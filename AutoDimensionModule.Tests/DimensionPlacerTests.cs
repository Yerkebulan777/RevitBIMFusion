using System.Linq;
using AutoDimensionModule.Services;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

// Чистый порядок расстановки (DimensionPlacer.Plan) — без Revit API.
// Контракт: периметр по плотности BoundElementId (число / длина), затем горизонтальные
// комнаты (|X| >= |Y|), затем вертикальные; внутри каждой группы — тот же SortByBoundDensity.
public class DimensionPlacerTests
{
    private static DimensionPlacementLine Line(
        int sourceIndex, double dx, double dy, double length, params long[] boundElementIds) =>
        new(new TopologyPoint(dx, dy), length, boundElementIds, sourceIndex);

    [Fact]
    public void PerimeterOrderedByBoundDensityDescending()
    {
        // 4 id / 100 = 0.04 vs 1 id / 50 = 0.02 → индекс 1 первым.
        var perimeter = new[] { Line(0, 1, 0, 50, 1), Line(1, 1, 0, 100, 1, 2, 3, 4) };

        IReadOnlyList<DimensionPlacementLine> ordered = DimensionPlacer.Plan(perimeter, []);

        Assert.Equal(new[] { 1, 0 }, ordered.Select(static p => p.SourceIndex));
    }

    [Fact]
    public void SameBoundCountShorterLineFirst()
    {
        // Одинаково 2 id: 50 → 0.04, 100 → 0.02.
        var perimeter = new[] { Line(0, 1, 0, 100, 1, 2), Line(1, 1, 0, 50, 3, 4) };

        IReadOnlyList<DimensionPlacementLine> ordered = DimensionPlacer.Plan(perimeter, []);

        Assert.Equal(new[] { 1, 0 }, ordered.Select(static p => p.SourceIndex));
    }

    [Fact]
    public void RoomsHorizontalBeforeVerticalThenBoundDensity()
    {
        var rooms = new[]
        {
            Line(0, 0, 1, 20, 1, 2, 3, 4), // вертикальная, 4/20 = 0.20
            Line(1, 1, 0, 30, 1),          // горизонтальная, 1/30 ≈ 0.033
            Line(2, 1, 0, 70, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14), // горизонтальная, 14/70 = 0.20
        };

        IReadOnlyList<DimensionPlacementLine> ordered = DimensionPlacer.Plan([], rooms);

        Assert.Equal(new[] { 2, 1, 0 }, ordered.Select(static p => p.SourceIndex));
    }

    [Fact]
    public void FullOrderPerimeterThenRooms()
    {
        var perimeter = new[] { Line(0, 1, 0, 10, 1), Line(1, 1, 0, 40, 1, 2, 3, 4, 5, 6, 7, 8) };
        var rooms = new[]
        {
            Line(2, 0, 1, 5, 1),   // вертикальная
            Line(3, 1, 0, 100, 1), // горизонтальная
        };

        IReadOnlyList<DimensionPlacementLine> ordered = DimensionPlacer.Plan(perimeter, rooms);

        Assert.Equal(new[] { 1, 0, 3, 2 }, ordered.Select(static p => p.SourceIndex));
    }

    [Fact]
    public void ZeroLengthGoesLast()
    {
        var perimeter = new[] { Line(0, 1, 0, 0, 1, 2, 3, 4, 5), Line(1, 1, 0, 10, 1) };

        IReadOnlyList<DimensionPlacementLine> ordered = DimensionPlacer.Plan(perimeter, []);

        Assert.Equal(new[] { 1, 0 }, ordered.Select(static p => p.SourceIndex));
    }

    [Fact]
    public void EqualDensityKeepsSourceIndexOrder()
    {
        var perimeter = new[] { Line(0, 1, 0, 10, 1), Line(1, 1, 0, 10, 2) };

        IReadOnlyList<DimensionPlacementLine> ordered = DimensionPlacer.Plan(perimeter, []);

        Assert.Equal(new[] { 0, 1 }, ordered.Select(static p => p.SourceIndex));
    }

    [Fact]
    public void EmptyInputsYieldEmptyOrder()
    {
        IReadOnlyList<DimensionPlacementLine> ordered = DimensionPlacer.Plan([], []);

        Assert.Empty(ordered);
    }
}
