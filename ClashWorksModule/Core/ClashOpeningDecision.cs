namespace ClashWorksModule.Core;

/// <summary>
/// Chooses the existing task or opening and decides the action and size using measured candidate facts.
/// </summary>
internal static class ClashOpeningDecision
{
    /// <summary>The level and the rounding steps the opening of one plan is sized with.</summary>
    public readonly record struct Sizing(double LevelElevation, double SizeStep, double ElevationStep, bool IsWall);

    /// <summary>The action, the box the clash has to end up with, and the box that is asked for or cut.</summary>
    public readonly record struct Resolution(ClashOpeningActionKind Action, Box3D EffectiveRequired, Box3D Sized);

    public sealed record Candidate<T>(
        T Element, Box3D? Box, bool IsRound = false, bool TaggedForClash = false, bool HasOtherPairs = false);

    public readonly record struct Requirements(
        Box3D Required,
        double MinDepth,
        double MaxDepth,
        double MergeGap,
        ClashOpeningPipeDrift? Drift,
        Sizing Sizing);

    public static (Candidate<T>? Match, Resolution Resolution) Plan<T>(
        Requirements input, IEnumerable<Candidate<T>> candidates, Func<Candidate<T>?, bool> needsTypeOrLevelChange)
    {
        Candidate<T>? match = SelectCandidate(input, candidates);
        bool needsCorrection = needsTypeOrLevelChange(match);
        bool tagged = match is { TaggedForClash: true };
        bool keepExisting = match is not null && (!tagged || match.HasOtherPairs);
        Box3D? existing = match?.Box;
        Resolution resolution = match is { IsRound: true }
            ? ResolveRound(input, existing, tagged, keepExisting, needsCorrection)
            : ResolveRect(input, existing, tagged, keepExisting, needsCorrection);
        return (match, resolution);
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

            bool covers = candidate.IsRound
                ? ClashOpeningSizing.CircleCoversClash(box, input.Required, input.Drift)
                : ClashOpeningSizing.Covers(box, input.Required);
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

    private static Resolution ResolveRect(Requirements input, Box3D? existing, bool tagged, bool keepExisting, bool needsCorrection)
    {
        // Preserve what a neighbour or a shared task already opens.
        Box3D effectiveRequired = keepExisting && existing is { } kept
            ? ClashOpeningSizing.ComputeMergedRequired(kept, input.Required, input.MinDepth, input.MaxDepth)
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

    /// <summary>
    /// A round task is only ever grown and never shrunk, so an opening it already gives a neighbour stays. One ClashWorks
    /// owes to this clash alone is cut to the clash; one that also opens other clashes keeps what they need.
    /// </summary>
    private static Resolution ResolveRound(Requirements input, Box3D? existing, bool tagged, bool keepCentre, bool needsCorrection)
    {
        Box3D required = input.Required;
        Box3D? retained = keepCentre ? existing : null;
        ClashOpeningCircle centre = retained is { } kept
            ? ClashOpeningCircle.InscribedIn(kept)
            : new ClashOpeningCircle((required.MinX + required.MaxX) / 2, (required.MinY + required.MaxY) / 2, 0);
        double needed = ClashOpeningSizing.RequiredCircleRadius(required, input.Drift, centre);
        double radius = ClashOpeningSizing.RoundUp(needed, input.Sizing.SizeStep);
        double minDepth = required.MinZ;
        double maxDepth = required.MaxZ;
        if (retained is { } retainedBox)
        {
            radius = Math.Max(centre.Radius, radius);
            minDepth = Math.Min(retainedBox.MinZ, minDepth);
            maxDepth = Math.Max(retainedBox.MaxZ, maxDepth);
        }

        var target = new Box3D(
            centre.CenterX - radius, centre.CenterY - radius, minDepth,
            centre.CenterX + radius, centre.CenterY + radius, maxDepth);

        if (existing is { } box
            && ClashOpeningSizing.CircleCoversClash(box, required, input.Drift)
            && !needsCorrection
            && (keepCentre || ClashOpeningSizing.MatchesBox(box, target)))
        {
            return new Resolution(ClashOpeningActionKind.AlreadyCurrent, required, box);
        }

        bool correct = tagged || needsCorrection;
        return new Resolution(correct ? ClashOpeningActionKind.Update : ClashOpeningActionKind.Merge, required, target);
    }

    private static Box3D Size(Box3D required, Sizing sizing) =>
        ClashOpeningSizing.Size(required, sizing.LevelElevation, sizing.SizeStep, sizing.ElevationStep, sizing.IsWall);
}
