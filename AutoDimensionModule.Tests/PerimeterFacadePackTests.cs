using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

// Пакет фасада: до PerimeterFacadeMaxWythes слоёв (обшивка/утеплитель + конструкция),
// BFS по касанию капсул от наружной кожи flood.
public class PerimeterFacadePackTests
{
    private const double Cell = 0.1;
    private const double LayerHalfWidth = 0.1;
    private const double LayerSpacing = 0.2;

    private static PerimeterFacadePack.Capsule Horizontal(
        long id,
        double x0,
        double x1,
        double y,
        double halfWidth) =>
        new(id, new XYZ(x0, y, 0), new XYZ(1, 0, 0), x1 - x0, halfWidth);

    private static PerimeterFacadePack.Capsule Vertical(
        long id,
        double y0,
        double y1,
        double x,
        double halfWidth) =>
        new(id, new XYZ(x, y0, 0), new XYZ(0, 1, 0), y1 - y0, halfWidth);

    private static PerimeterFacadePack.Capsule Layer(long id, int index) =>
        Vertical(id, 0, 10, x: index * LayerSpacing, halfWidth: LayerHalfWidth);

    private static IReadOnlyList<(long Id, long ExposedId)> Expand(
        HashSet<long> exposed,
        params PerimeterFacadePack.Capsule[] capsules) =>
        PerimeterFacadePack.CollectTouching(capsules, exposed, Cell);

    [Fact]
    public void InsulationSkinPullsTouchingStructuralWall()
    {
        PerimeterFacadePack.Capsule insulation = Vertical(1, 0, 1, x: 0, halfWidth: 0.05);
        PerimeterFacadePack.Capsule structural = Vertical(2, 0, 10, x: 0.25, halfWidth: 0.2);

        IReadOnlyList<(long Id, long ExposedId)> added = Expand([1], insulation, structural);

        (long id, long exposedId) = Assert.Single(added);
        Assert.Equal(2, id);
        Assert.Equal(1, exposedId);
    }

    // Толстая стена (≥ 200 мм) входит в пакет, но стену за ней вглубь не тянет.
    [Fact]
    public void BearingWallStopsThePackInward()
    {
        PerimeterFacadePack.Capsule insulation = Vertical(1, 0, 10, x: 0, halfWidth: 0.05);
        PerimeterFacadePack.Capsule bearing = Vertical(2, 0, 10, x: 0.4, halfWidth: 0.4);
        PerimeterFacadePack.Capsule inner = Vertical(3, 0, 10, x: 1.2, halfWidth: 0.1);

        (long id, long _) = Assert.Single(Expand([1], insulation, bearing, inner));

        Assert.Equal(2, id);
    }

    [Fact]
    public void FarParallelWallIsNotAdded()
    {
        PerimeterFacadePack.Capsule skin = Vertical(1, 0, 10, x: 0, halfWidth: 0.2);
        PerimeterFacadePack.Capsule interior = Vertical(2, 0, 10, x: 5, halfWidth: 0.2);

        Assert.Empty(Expand([1], skin, interior));
    }

    [Fact]
    public void PerpendicularInteriorStubIsNotAdded()
    {
        PerimeterFacadePack.Capsule facade = Vertical(1, 0, 10, x: 0, halfWidth: 0.2);
        PerimeterFacadePack.Capsule stub = Horizontal(2, x0: 0.2, x1: 3, y: 5, halfWidth: 0.15);

        Assert.Empty(Expand([1], facade, stub));
    }

    [Fact]
    public void SixthStackedWytheIsNotAdded()
    {
        int max = DimensionThresholds.PerimeterFacadeMaxWythes;
        PerimeterFacadePack.Capsule[] layers = Enumerable.Range(0, max + 1)
            .Select(i => Layer(i + 1, i))
            .ToArray();

        IReadOnlyList<(long Id, long ExposedId)> added = Expand([1], layers);

        // Слои 2…max по порядку, каждый от предыдущего; max + 1 за пределом пакета.
        Assert.Equal(max - 1, added.Count);
        for (int i = 0; i < added.Count; i++)
        {
            Assert.Equal(i + 2, added[i].Id);
            Assert.Equal(i + 1, added[i].ExposedId);
        }
    }

    [Fact]
    public void AlreadyExposedIdIsNotReturned()
    {
        PerimeterFacadePack.Capsule a = Vertical(1, 0, 10, x: 0, halfWidth: 0.2);
        PerimeterFacadePack.Capsule b = Vertical(2, 0, 10, x: 0.4, halfWidth: 0.2);

        Assert.Empty(Expand([1, 2], a, b));
    }

    [Fact]
    public void DisjointAlongIsNotAdded()
    {
        PerimeterFacadePack.Capsule skin = Vertical(1, 0, 2, x: 0, halfWidth: 0.2);
        PerimeterFacadePack.Capsule other = Vertical(2, 8, 12, x: 0.4, halfWidth: 0.2);

        Assert.Empty(Expand([1], skin, other));
    }

    [Fact]
    public void ColumnSeedDoesNotPullParallelWall()
    {
        PerimeterFacadePack.Capsule columnEdge = Vertical(8, 4, 5, x: 0, halfWidth: 0.2) with { IsColumn = true };
        PerimeterFacadePack.Capsule wall = Vertical(2, 0, 10, x: 0.4, halfWidth: 0.2);

        Assert.Empty(Expand([8], columnEdge, wall));
    }

    [Fact]
    public void CoveredAlongUsesWallSeedOverlapNotFullAxis()
    {
        PerimeterFacadePack.Capsule insulation = Vertical(1, 0, 2, x: 0, halfWidth: 0.05);
        PerimeterFacadePack.Capsule structural = Vertical(2, 0, 10, x: 0.25, halfWidth: 0.2);

        IReadOnlyList<(double From, double To)> covered = PerimeterFacadePack.CoveredAlong(
            structural,
            [insulation, structural],
            [1],
            Cell);

        (double from, double to) = Assert.Single(covered);
        Assert.InRange(from, -Cell, Cell);
        Assert.InRange(to, 2 - Cell, 2 + Cell);
    }
}
