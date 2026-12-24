namespace ClashWorksModule.Core;

/// <summary>The edge covered by a rectangular overlap. The bottom is trimmed by profile only.</summary>
internal enum ClashWallFit
{
    None,
    Top,
    Bottom,
    Start,
    End,
}

internal static class ClashWallJoinRules
{
    /// <summary>Relative tolerance of volumes and areas.</summary>
    public const double SizeTolerance = 0.01;

    /// <summary>Relative tolerance of a profile trim: a mitred end makes the two faces differ a little.</summary>
    public const double PrismTolerance = 0.05;

    /// <summary>Feet; about Revit's short curve tolerance.</summary>
    private const double LengthTolerance = 0.0025;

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

    /// <summary>
    /// Whether an overlap piece goes through the wall: about the same area on both faces and the volume of a prism
    /// between them. A mitred end shifts one face by up to half the wall width (45°).
    /// </summary>
    public static bool IsPrism(double volume, double frontArea, double backArea, double shift, double wallWidth) =>
        frontArea > 0
        && Math.Abs(frontArea - backArea) <= PrismTolerance * frontArea
        && Math.Abs(volume - (frontArea * wallWidth)) <= PrismTolerance * frontArea * wallWidth
        && shift <= wallWidth / 2;

    /// <summary>
    /// Which wall parameter removes the overlap, both given in the wall's facade axes: U runs along the location
    /// line from start to end. <see cref="ClashWallFit.None"/> leaves the wall to the profile trim.
    /// </summary>
    public static ClashWallFit Fit(
        (double MinU, double MaxU, double MinZ, double MaxZ) wall,
        (double MinU, double MaxU, double MinZ, double MaxZ) overlap,
        double overlapArea,
        double tolerance)
    {
        // A slanted or notched overlap has the bounding box of a strip but less area: an offset would take too much.
        double box = (overlap.MaxU - overlap.MinU) * (overlap.MaxZ - overlap.MinZ);
        if (overlapArea < box * (1 - SizeTolerance))
        {
            return ClashWallFit.None;
        }

        bool start = overlap.MinU <= wall.MinU + tolerance;
        bool end = overlap.MaxU >= wall.MaxU - tolerance;
        bool bottom = overlap.MinZ <= wall.MinZ + tolerance;
        bool top = overlap.MaxZ >= wall.MaxZ - tolerance;
        if (start && end)
        {
            return top == bottom ? ClashWallFit.None : top ? ClashWallFit.Top : ClashWallFit.Bottom;
        }
        if (top && bottom)
        {
            return start == end ? ClashWallFit.None : start ? ClashWallFit.Start : ClashWallFit.End;
        }
        return ClashWallFit.None;
    }

    /// <summary>A profile trim keeps one piece of wall and the same number of loops: no new hole, none opened.</summary>
    public static bool IsEdgeTrim(int solids, int loopsBefore, int loopsAfter) => solids == 1 && loopsBefore == loopsAfter;

    /// <summary>The depth of a trim is the smaller facade side of an overlap piece.</summary>
    public static bool ExceedsTrim(double du, double dz, double max) => Math.Min(du, dz) > max + LengthTolerance;

    public static bool WithinTrimLimit(ClashWallFit fit, double length, double height, double max) =>
        fit switch
        {
            ClashWallFit.Start or ClashWallFit.End => length >= 0 && length <= max,
            ClashWallFit.Top or ClashWallFit.Bottom => height >= 0 && height <= max,
            _ => !ExceedsTrim(length, height, max),
        };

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
