namespace ClashWorksModule.Core;

internal static class ClashWallJoinRules
{
    /// <summary>Feet; wall widths closer than this are equal.</summary>
    private const double WidthTolerance = 1e-6;

    /// <summary>
    /// Plan group of a pair: either side can skip it. One wall of two in «Авто» is enough to try;
    /// against a floor only the wall may change, so its group decides.
    /// </summary>
    public static ClashWallGroup PairGroup(ClashWallGroup first, ClashWallGroup second, ClashHostKind secondKind) =>
        first == ClashWallGroup.Skip || second == ClashWallGroup.Skip ? ClashWallGroup.Skip
        : secondKind == ClashHostKind.Floor ? first
        : first == ClashWallGroup.Cut || second == ClashWallGroup.Cut ? ClashWallGroup.Cut
        : ClashWallGroup.Manual;

    /// <summary>Only a wall in «Авто» may lose volume, and a skipped wall is never touched.</summary>
    public static bool CanJoin(ClashWallGroup cutting, ClashWallGroup cut) =>
        cutting != ClashWallGroup.Skip && cut == ClashWallGroup.Cut;

    public static bool IsDuplicate(double common, double firstVolume, double secondVolume, double percent) =>
        common >= percent / 100 * Math.Min(firstVolume, secondVolume);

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
