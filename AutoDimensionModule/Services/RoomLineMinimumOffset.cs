namespace AutoDimensionModule.Services;

internal static class RoomLineMinimumOffset
{
    internal readonly record struct Constraint(double BoundaryPerpOffset, double StandardOffset);

    internal static double Resolve(double averagedPerpOffset, IReadOnlyList<Constraint> constraints)
    {
        double resolved = averagedPerpOffset;

        foreach (Constraint constraint in constraints)
        {
            resolved = Math.Max(resolved, constraint.BoundaryPerpOffset + (constraint.StandardOffset / 2.0));
        }

        return resolved;
    }
}
