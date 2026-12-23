namespace ClashWorksModule.Core;

internal static class ClashWallJoinRules
{
    private const double DuplicateRatio = 0.95;

    /// <summary>Feet; wall widths closer than this are equal.</summary>
    private const double WidthTolerance = 1e-6;

    public static bool IsDuplicate(double common, double firstVolume, double secondVolume) =>
        common >= DuplicateRatio * Math.Min(firstVolume, secondVolume);

    /// <summary>
    /// Whether the first wall keeps the common volume of the join.
    /// <paramref name="firstAlreadyCuts"/> is null when the walls are not joined yet.
    /// </summary>
    public static bool FirstCuts(double firstWidth, double secondWidth, bool? firstAlreadyCuts, long firstId, long secondId)
    {
        if (Math.Abs(firstWidth - secondWidth) > WidthTolerance)
        {
            return firstWidth > secondWidth;
        }
        return firstAlreadyCuts ?? firstId < secondId;
    }
}
