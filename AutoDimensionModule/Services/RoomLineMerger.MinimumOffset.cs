namespace AutoDimensionModule.Services;

internal static partial class RoomLineMerger
{
    internal readonly record struct MinimumOffsetConstraint(double BoundaryPerpOffset, double StandardOffset);

    internal static double ResolveMinimumOffset(double averagedPerpOffset, IReadOnlyList<MinimumOffsetConstraint> constraints)
    {
        double resolved = averagedPerpOffset;

        foreach (MinimumOffsetConstraint constraint in constraints)
        {
            resolved = Math.Max(resolved, constraint.BoundaryPerpOffset + (constraint.StandardOffset / 2.0));
        }

        return resolved;
    }
}
