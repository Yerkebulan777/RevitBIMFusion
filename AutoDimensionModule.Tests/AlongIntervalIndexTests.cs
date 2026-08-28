using AutoDimensionModule.Services;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class AlongIntervalIndexTests
{
    private static readonly TopologyPoint Along = new(1, 0);
    private static readonly TopologyPoint Diagonal = new TopologyPoint(1, 1).Normalize();

    [Fact]
    public void AnyIntersectsMatchesBruteForceOnHorizontalAxis()
    {
        PlanElementOutline[] obstacles =
        [
            Box(0, -5, 10, 5),
            Box(50, -2, 60, 2),
            Box(100, 0, 110, 8),
        ];
        var index = new AlongIntervalIndex(Along, obstacles);
        PlanElementOutline[] candidates =
        [
            Box(5, -1, 15, 1),
            Box(20, -1, 30, 1),
            Box(55, -1, 58, 1),
            Box(95, -1, 105, 1),
        ];

        foreach (PlanElementOutline candidate in candidates)
        {
            Assert.Equal(BruteForceIntersects(obstacles, candidate), index.AnyIntersects(candidate));
        }
    }

    [Fact]
    public void AnyIntersectsMatchesBruteForceOnDiagonalAxis()
    {
        PlanElementOutline[] obstacles =
        [
            Box(0, 0, 20, 20),
            Box(40, 10, 60, 30),
        ];
        var index = new AlongIntervalIndex(Diagonal, obstacles);
        PlanElementOutline[] candidates =
        [
            Box(5, 5, 15, 15),
            Box(25, 0, 35, 10),
            Box(45, 15, 55, 25),
        ];

        foreach (PlanElementOutline candidate in candidates)
        {
            Assert.Equal(BruteForceIntersects(obstacles, candidate), index.AnyIntersects(candidate));
        }
    }

    [Fact]
    public void AddAppendsDynamicObstacles()
    {
        var index = new AlongIntervalIndex(Along, [Box(0, -1, 10, 1)]);
        PlanElementOutline candidate = Box(20, -1, 25, 1);

        Assert.False(index.AnyIntersects(candidate));
        index.Add(Box(18, -1, 22, 1));
        Assert.True(index.AnyIntersects(candidate));
    }

    [Fact]
    public void AlongSeparationSkipsFullIntersectsWhenPerpIsClear()
    {
        PlanElementOutline[] obstacles = [Box(0, 10, 10, 20)];
        var index = new AlongIntervalIndex(Along, obstacles);
        PlanElementOutline candidate = Box(2, -2, 8, 2);

        Assert.False(index.AnyIntersects(candidate));
        Assert.False(candidate.Intersects(obstacles[0]));
    }

    private static bool BruteForceIntersects(IReadOnlyList<PlanElementOutline> obstacles, PlanElementOutline candidate)
    {
        foreach (PlanElementOutline obstacle in obstacles)
        {
            if (candidate.Intersects(obstacle))
            {
                return true;
            }
        }

        return false;
    }

    private static PlanElementOutline Box(double minX, double minY, double maxX, double maxY) =>
        new(new TopologyPoint(minX, minY), new TopologyPoint(maxX, maxY));
}
