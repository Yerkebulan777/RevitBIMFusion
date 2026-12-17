namespace ClashWorksModule.Core;

internal static class PipeContact
{
    public const double NeighbourToleranceMm = 10;

    /// <summary>Two straight pipe axes A and B: lengths, cosine between directions, start-to-start offset projected on each axis, and its squared length.</summary>
    public readonly record struct Axes(double LengthA, double LengthB, double Cosine, double AlongA, double AlongB, double SeparationSquared);

    // Closest points on two straight axes, parameterised by distance from each start.
    // For parallel axes, compare the projected spans before checking radial distance.
    public static bool SidesTouch(Axes axes, double radii, double tolerance)
    {
        (double lengthA, double lengthB, double cosine, double alongA, double alongB, double separationSquared) = axes;
        double denominator = 1 - cosine * cosine;
        double limit = radii + tolerance;
        if (denominator < 1e-12)
        {
            double end = alongA + cosine * lengthB;
            return Math.Max(alongA, end) >= 0 && Math.Min(alongA, end) <= lengthA
                && separationSquared - alongA * alongA <= limit * limit;
        }

        double closestA = (alongA - cosine * alongB) / denominator;
        double closestB = cosine * closestA - alongB;
        if (closestA < 0 || closestA > lengthA || closestB < 0 || closestB > lengthB)
        {
            return false;
        }

        double distanceSquared = separationSquared - closestA * alongA + closestB * alongB;
        return distanceSquared <= limit * limit;
    }
}
