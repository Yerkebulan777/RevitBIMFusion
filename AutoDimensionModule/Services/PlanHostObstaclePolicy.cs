using GeometryUtils;

namespace AutoDimensionModule.Services;

internal static class PlanHostObstaclePolicy
{
    private const double OrientationTolerance = 1e-9;

    internal static bool IncludesWall(TopologyPoint dimensionDirection, TopologyPoint wallDirection)
    {
        if (dimensionDirection.IsZeroLength() || wallDirection.IsZeroLength())
        {
            return false;
        }

        TopologyPoint dimension = dimensionDirection.Normalize();
        TopologyPoint wall = wallDirection.Normalize();
        return Math.Abs(dimension.Cross(wall)) < OrientationTolerance
            || Math.Abs(dimension.Dot(wall)) < OrientationTolerance;
    }
}
