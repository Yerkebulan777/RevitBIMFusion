namespace ClashWorksModule.Core;

/// <summary>
/// Chooses the existing task or opening and decides the action and size using measured candidate facts.
/// </summary>
internal static class ClashOpeningDecision
{
    public enum CutResult { Verified, RetryNative, Reject }

    // An existing opening can move or shrink. Compare a new cut only with an intact host.
    public static CutResult CheckNewCut(double before, double after, double tolerance, bool usingFamily)
    {
        if (before > 0 && before < double.PositiveInfinity && after > 0 && before - after > tolerance)
        {
            return CutResult.Verified;
        }
        return usingFamily ? CutResult.RetryNative : CutResult.Reject;
    }

    /// <summary>The level and the rounding steps the opening of one plan is sized with.</summary>
    public readonly record struct Sizing(double LevelElevation, double SizeStep, double ElevationStep, bool IsWall);

    /// <summary>The action, the box the clash has to end up with, and the box that is asked for or cut.</summary>
    public readonly record struct Resolution(ClashOpeningActionKind Action, Box3D EffectiveRequired, Box3D Sized);

    public sealed record Candidate<T>(T Element, Box3D? Box, bool TaggedForClash = false, bool HasOtherPairs = false);

    public readonly record struct Requirements(
        Box3D Required,
        double MergeGap,
        Sizing Sizing);

    public static (Candidate<T>? Match, Resolution Resolution) Plan<T>(
        Requirements input, IEnumerable<Candidate<T>> candidates, Func<Candidate<T>?, bool> needsTypeOrLevelChange)
    {
        Candidate<T>? match = SelectCandidate(input, candidates);
        bool needsCorrection = needsTypeOrLevelChange(match);
        bool tagged = match is { TaggedForClash: true };
        bool keepExisting = match is not null && (!tagged || match.HasOtherPairs);
        return (match, Resolve(input, match?.Box, tagged, keepExisting, needsCorrection));
    }

    private static Candidate<T>? SelectCandidate<T>(Requirements input, IEnumerable<Candidate<T>> candidates)
    {
        Candidate<T>? best = null;
        bool bestCovers = false;
        double bestDistance = double.PositiveInfinity;
        foreach (Candidate<T> candidate in candidates)
        {
            if (candidate.TaggedForClash)
            {
                return candidate;
            }
            if (candidate.Box is not { } box)
            {
                continue;
            }

            bool covers = ClashOpeningSizing.Covers(box, input.Required);
            if (!covers && !ClashOpeningSizing.CanMergeInOpeningPlane(box, input.Required, input.MergeGap))
            {
                continue;
            }

            double distance = ClashOpeningSizing.SquaredDistanceInOpeningPlane(box, input.Required);
            if (best is null || (covers && !bestCovers) || (covers == bestCovers && distance < bestDistance))
            {
                best = candidate;
                bestCovers = covers;
                bestDistance = distance;
            }
        }
        return best;
    }

    private static Resolution Resolve(Requirements input, Box3D? existing, bool tagged, bool keepExisting, bool needsCorrection)
    {
        // Preserve what a neighbour or a shared task already opens.
        Box3D effectiveRequired = keepExisting && existing is { } kept
            ? ClashOpeningSizing.ComputeMergedRequired(kept, input.Required)
            : input.Required;
        ClashOpeningActionKind action = tagged ? ClashOpeningActionKind.Update
            : existing.HasValue ? ClashOpeningActionKind.Merge : ClashOpeningActionKind.Create;
        var resolution = new Resolution(action, effectiveRequired, Size(effectiveRequired, input.Sizing));
        if (existing is not { } box || !ClashOpeningSizing.Covers(box, effectiveRequired))
        {
            return resolution;
        }

        // A covering task that only lacks the chosen type or level is corrected in place, not merged with.
        if (action == ClashOpeningActionKind.Merge && needsCorrection)
        {
            return resolution with { Action = ClashOpeningActionKind.Update };
        }

        // Nothing left to change: the clash only needs its report entry.
        bool current = !needsCorrection && (keepExisting || ClashOpeningSizing.MatchesBox(box, resolution.Sized));
        return current ? resolution with { Action = ClashOpeningActionKind.AlreadyCurrent, Sized = box } : resolution;
    }

    private static Box3D Size(Box3D required, Sizing sizing) =>
        ClashOpeningSizing.Size(required, sizing.LevelElevation, sizing.SizeStep, sizing.ElevationStep, sizing.IsWall);
}
