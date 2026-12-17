namespace ClashWorksModule.Core;

internal static class PipeContact
{
    public const double NeighbourToleranceMm = 10;

    // Closest points on two straight axes, parameterised by distance from each start.
    // For parallel axes, compare the projected spans before checking radial distance.
    public static bool SidesTouch(double lengthA, double lengthB, double cosine, double alongA,
        double alongB, double separationSquared, double radii, double tolerance)
    {
        double denominator = 1 - cosine * cosine;
        double limit = radii + tolerance;
        if (denominator < 1e-12)
        {
            double end = alongA + cosine * lengthB;
            return Math.Max(alongA, end) >= 0 && Math.Min(alongA, end) <= lengthA
                && separationSquared - alongA * alongA <= limit * limit;
        }

        double a = (alongA - cosine * alongB) / denominator;
        double b = cosine * a - alongB;
        if (a < 0 || a > lengthA || b < 0 || b > lengthB)
        {
            return false;
        }

        double distanceSquared = separationSquared - a * alongA + b * alongB;
        return distanceSquared <= limit * limit;
    }
}
