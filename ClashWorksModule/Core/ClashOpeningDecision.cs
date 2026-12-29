namespace ClashWorksModule.Core;

/// <summary>
/// Chooses the existing task or opening and decides the action and size using measured candidate facts.
/// </summary>
internal static class ClashOpeningDecision
{
    public enum CutResult { Verified, RetryNative, Reject }

    public enum LinkedTaskFit { NotATask, TooSmall, Fits }

    public enum LinkedRole { None, SizesCut, Stands, Blocks }

    /// <summary>Openings and tasks are only for plumbing, HVAC, equipment and the tasks of links, not for cable trays and conduits.</summary>
    public static bool TakesOpening(ClashOpeningServiceKind kind) => kind != ClashOpeningServiceKind.Tray;

    /// <summary>
    /// Equipment and a straight pipe or duct take an opening only when they go through the host, not when they touch a
    /// face or end inside. Their fittings are shorter than the host and are not asked to. A link's task only has to reach
    /// into it, whatever its own depth: the opening is cut through anyway. <paramref name="throughTolerance"/> is for what
    /// goes through; a task only touches a face by the same <c>TouchFeet</c> as a neighbour's or a linked one.
    /// </summary>
    public static bool StopsShort(ClashOpeningServiceKind kind, bool isRun, Box3D body, (double Min, double Max) depth, double throughTolerance) => kind switch
    {
        ClashOpeningServiceKind.Task => LiesOutside(body, depth, TouchFeet),
        ClashOpeningServiceKind.Equipment => !GoesThrough(body, depth, throughTolerance),
        ClashOpeningServiceKind.Pipe or ClashOpeningServiceKind.Duct => isRun && !GoesThrough(body, depth, throughTolerance),
        _ => false,
    };

    /// <summary>Whether a body has something between the host faces and crosses a task in the opening plane: it is in that task.</summary>
    public static bool StandsInTask(Box3D body, IReadOnlyList<Box3D> tasks, (double Min, double Max) depth, double tolerance) =>
        !LiesOutside(body, depth, tolerance)
        && tasks.Any(task => ClashOpeningSizing.Overlaps(body with { MinZ = task.MinZ, MaxZ = task.MaxZ }, task));

    /// <summary>
    /// Whether the segment between two points of the opening plane cuts a box. The box of a slanted run covers far more
    /// than the run, so for one along a slab the boxes alone do not tell.
    /// </summary>
    public static bool SegmentCrosses(Box3D box, (double X, double Y) from, (double X, double Y) to) =>
        SegmentCrosses(box, (from.X, from.Y, box.MinZ), (to.X, to.Y, box.MinZ));

    /// <summary>
    /// Whether the 3D segment cuts a box: strict in X and Y (edges and corners do not count) and inclusive in Z so a
    /// horizontal run lying on a slab face still counts while a slanted run passing above or below it is rejected.
    /// </summary>
    public static bool SegmentCrosses(Box3D box, (double X, double Y, double Z) from, (double X, double Y, double Z) to)
    {
        if (from == to
            || ClipAxis((0, 1), (from.X, to.X), (box.MinX, box.MaxX)) is not { } xSpan
            || ClipAxis(xSpan, (from.Y, to.Y), (box.MinY, box.MaxY)) is not { } xySpan)
        {
            return false;
        }
        return ClipAxis(xySpan, (from.Z, to.Z), (box.MinZ, box.MaxZ), inclusive: true) is { } xyzSpan
            && xyzSpan.Min < xyzSpan.Max;
    }

    private static (double Min, double Max)? ClipAxis((double Min, double Max) span, (double From, double To) segment, (double Min, double Max) bounds, bool inclusive = false)
    {
        double delta = segment.To - segment.From;
        if (delta == 0)
        {
            bool inside = inclusive
                ? segment.From >= bounds.Min && segment.From <= bounds.Max
                : segment.From > bounds.Min && segment.From < bounds.Max;
            return inside ? span : null;
        }
        double t0 = (bounds.Min - segment.From) / delta;
        double t1 = (bounds.Max - segment.From) / delta;
        if (t0 > t1)
        {
            (t0, t1) = (t1, t0);
        }
        double enter = Math.Max(span.Min, t0);
        double exit = Math.Min(span.Max, t1);
        bool overlaps = inclusive ? enter <= exit : enter < exit;
        return overlaps ? (enter, exit) : null;
    }

    // 2.5 mm: a face that is only touched, float noise included.
    private const double TouchFeet = 2.5 / 304.8;

    /// <summary>
    /// Whether a link's task that is not the clash itself belongs to this host: it goes through, or its middle is inside.
    /// One of a wall or slab close by only reaches in.
    /// </summary>
    public static bool IsHostsTask(Box3D task, (double Min, double Max) depth) =>
        GoesThrough(task, depth, TouchFeet) || ClashOpeningSizing.IsCentredInDepth(task, depth);

    private static bool GoesThrough(Box3D body, (double Min, double Max) depth, double tolerance) =>
        body.MinZ <= depth.Min + tolerance && body.MaxZ >= depth.Max - tolerance;

    /// <summary>Whether a body has nothing between the host faces; one that only touches a face is outside.</summary>
    public static bool LiesOutside(Box3D body, (double Min, double Max) depth, double tolerance) =>
        body.MaxZ <= depth.Min + tolerance || body.MinZ >= depth.Max - tolerance;

    /// <summary>
    /// The side of a rectangle nearest to the X axis, pointing its way, from the direction of either side. Turned by a
    /// right angle it is the same rectangle, so one standing square keeps the X axis.
    /// </summary>
    public static (double X, double Y) SideNearestX(double x, double y)
    {
        (double X, double Y) side = Math.Abs(x) >= Math.Abs(y) ? (x, y) : (y, -x);
        return side.X < 0 ? (-side.X, -side.Y) : side;
    }

    // sin 25°: a run no steeper than this still lies along the slab, drainage falls included.
    private const double MaxAlongSlabAxisZ = 0.4226;

    /// <summary>
    /// Whether a service lies along a level slab instead of passing through it, by the Z of its unit directions: every
    /// one is no steeper than 25° from level. An elbow from a riser or a tee with a vertical branch passes through.
    /// </summary>
    public static bool RunsAlongSlab(params double[] axesZ) =>
        axesZ.Length > 0 && Array.TrueForAll(axesZ, axisZ => Math.Abs(axisZ) <= MaxAlongSlabAxisZ);

    /// <summary>
    /// The link families picked for the clashes: the smallest fitting one of every body that has any, how many bodies
    /// that is, and a family too small for a body nothing fits.
    /// </summary>
    public sealed record LinkedMatch<T>(IReadOnlyList<(T Element, Box3D Box)> Tasks, int Covered, (T Element, Box3D Box)? TooSmall);

    /// <summary>
    /// Whether a family of a linked model stands for the task of one service. Both boxes are in the opening axes:
    /// X and Y lie in the opening plane, Z runs through the host, whose faces are <paramref name="depth"/>.
    /// A task reaches into the host, at any depth, and covers the service with its insulation; our clearance is not asked of it.
    /// One that reaches no further than past the centre of the service is a neighbour's, not a small task of its own.
    /// It has no upper size: one opening often serves several services.
    /// </summary>
    public static LinkedTaskFit ClassifyLinkedTask(Box3D family, Box3D body, (double Min, double Max) depth)
    {
        if (LiesOutside(family, depth, TouchFeet))
        {
            return LinkedTaskFit.NotATask;
        }
        // The body is clipped to the host, so only the opening plane is left to compare.
        if (ClashOpeningSizing.Covers(family, body with { MinZ = family.MinZ, MaxZ = family.MaxZ }))
        {
            return LinkedTaskFit.Fits;
        }
        return ClashOpeningSizing.IsCentredOn(body, family) ? LinkedTaskFit.TooSmall : LinkedTaskFit.NotATask;
    }

    private static (T Element, Box3D Box)? FindCover<T>(Box3D body, IReadOnlyList<(T Element, Box3D Box)> families, (double Min, double Max) depth, List<(T Element, Box3D Box)> tooSmall)
    {
        (T Element, Box3D Box)? best = null;
        foreach (var family in families)
        {
            LinkedTaskFit fit = ClassifyLinkedTask(family.Box, body, depth);
            if (fit == LinkedTaskFit.TooSmall)
            {
                tooSmall.Add(family);
            }
            else if (fit == LinkedTaskFit.Fits && (best is not { } current || PlaneArea(family.Box) < PlaneArea(current.Box)))
            {
                best = family;
            }
        }
        return best;
    }

    private static double PlaneArea(Box3D box) => (box.MaxX - box.MinX) * (box.MaxY - box.MinY);

    /// <summary>
    /// One body an opening has to take, in the opening axes: what it fills, and what it asks for with its clearance.
    /// <c>Task</c> is set when the body is itself a link's task.
    /// </summary>
    public readonly record struct Taken<T>(Box3D Body, Box3D Cleared, T? Task) where T : class;

    /// <summary>
    /// Per-side midpoint between a covering task and a service's cleared box, never shrinking below the task.
    /// Depth is taken from <paramref name="cleared"/>.
    /// </summary>
    public static Box3D BlendTaskWithClearance(Box3D task, Box3D cleared) => new(
        Math.Min(task.MinX, (task.MinX + cleared.MinX) / 2),
        Math.Min(task.MinY, (task.MinY + cleared.MinY) / 2),
        cleared.MinZ,
        Math.Max(task.MaxX, (task.MaxX + cleared.MaxX) / 2),
        Math.Max(task.MaxY, (task.MaxY + cleared.MaxY) / 2),
        cleared.MaxZ);

    /// <summary>
    /// Whether a service belongs to a link task's opening zone: services that take openings reach across the merge gap
    /// using their cleared box, while trays only join when their body overlaps the task.
    /// </summary>
    public static bool IsInTaskReach(ClashOpeningServiceKind kind, Box3D body, Box3D cleared, Box3D taskBox, double mergeGap) =>
        TakesOpening(kind)
            ? ClashOpeningSizing.CanMergeInOpeningPlane(cleared, taskBox, mergeGap)
            : ClashOpeningSizing.Overlaps(body with { MinZ = taskBox.MinZ, MaxZ = taskBox.MaxZ }, taskBox);

    /// <summary>Whether a body stands in any of the given openings.</summary>
    public static bool StandsIn(Box3D body, IReadOnlyList<Box3D>? openings) =>
        openings?.Any(opening => StandsIn(body, opening)) == true;

    /// <summary>
    /// Whether a service that no longer meets the host is still measured through an opening ClashWorks already cut:
    /// services that take openings are rechecked against clearances, while trays already cleared count as solved.
    /// </summary>
    public static bool ShouldRecheckThroughOwnOpening(ClashOpeningServiceKind kind, Box3D body, IReadOnlyList<Box3D>? ownOpenings) =>
        TakesOpening(kind) && StandsIn(body, ownOpenings);

    public static Box3D Union(IEnumerable<Box3D> boxes) => boxes.Aggregate((all, box) => all.Union(box));

    /// <summary>
    /// The one sizing of a new opening and of the recheck of an existing one: which link tasks serve the bodies, and the
    /// box they need. A body that is a task is its own task, and a service inside it takes no other one.
    /// With <paramref name="sizedByTasks"/>, a service covered by a link task blends halfway per side where the task is
    /// tighter than clearance without shrinking the task. A service extending beyond a task keeps its full clearance and
    /// includes that task in the required bounds.
    /// </summary>
    public static (LinkedMatch<T> Tasks, Box3D Needed) Fit<T>(IReadOnlyList<Taken<T>> bodies, Func<IReadOnlyList<(T Element, Box3D Box)>> neighbours, (double Min, double Max) depth, bool sizedByTasks) where T : class
    {
        if (bodies.Count == 0)
        {
            throw new ArgumentException("At least one body is required.", nameof(bodies));
        }

        var own = new List<(T Element, Box3D Box)>();
        var services = new List<Taken<T>>();
        foreach (Taken<T> taken in bodies)
        {
            if (taken.Task is { } task)
            {
                own.Add((task, taken.Body));
            }
            else
            {
                services.Add(taken);
            }
        }

        var tasks = new List<(T Element, Box3D Box)>(own);
        Box3D cut = bodies[0].Cleared;
        IReadOnlyList<(T Element, Box3D Box)>? nearby = null;
        var smallForService = new List<(T Element, Box3D Box)>();
        (T Element, Box3D Box)? tooSmall = null;
        Box3D? needed = null;
        int uncovered = 0;
        void Include(Box3D box) => needed = needed is { } current ? current.Union(box) : box;

        if (sizedByTasks)
        {
            foreach ((_, Box3D box) in own)
            {
                Include(box with { MinZ = cut.MinZ, MaxZ = cut.MaxZ });
            }
        }
        foreach (Taken<T> service in services)
        {
            smallForService.Clear();
            (T Element, Box3D Box)? cover = FindCover(service.Body, own, depth, smallForService);
            if (cover is null)
            {
                nearby ??= neighbours();
                cover = FindCover(service.Body, nearby, depth, smallForService);
                if (cover is { } picked && !tasks.Contains(picked))
                {
                    tasks.Add(picked);
                }
            }

            if (cover is { } covering)
            {
                if (sizedByTasks)
                {
                    Include(BlendTaskWithClearance(covering.Box, service.Cleared));
                }
                continue;
            }

            tooSmall ??= smallForService.Count > 0 ? smallForService[0] : null;
            uncovered++;
            if (!sizedByTasks)
            {
                continue;
            }
            Include(service.Cleared);
            foreach ((_, Box3D partial) in smallForService)
            {
                Include(partial with { MinZ = cut.MinZ, MaxZ = cut.MaxZ });
            }
        }
        var match = new LinkedMatch<T>(tasks, bodies.Count - uncovered, tooSmall);
        return sizedByTasks ? (match, needed!.Value) : (match, Union(bodies.Select(taken => taken.Cleared)));
    }

    /// <summary>
    /// What a link's tasks do to the plan. <paramref name="hasOwn"/>: our model already holds a task or opening that
    /// comes before them.
    /// </summary>
    public static LinkedRole RoleOfLinked(int covered, int bodies, bool tooSmall, bool cutsOpening, bool hasOwn)
    {
        // Our own wall or slab is cut with our clearance anyway, so a task too small there forbids nothing.
        if (cutsOpening)
        {
            return covered > 0 ? LinkedRole.SizesCut : LinkedRole.None;
        }
        if (hasOwn || (covered == 0 && !tooSmall))
        {
            return LinkedRole.None;
        }
        // Placing one task of ours over services a link already serves would double their tasks.
        return covered == bodies ? LinkedRole.Stands : LinkedRole.Blocks;
    }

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

    /// <summary>
    /// The action, the box the clash has to end up with, and the box that is asked for or cut.
    /// <c>LeftOversized</c>: an existing one is too much larger than needed to be made smaller.
    /// </summary>
    public readonly record struct Resolution(ClashOpeningActionKind Action, Box3D EffectiveRequired, Box3D Sized, bool LeftOversized = false);

    /// <summary>
    /// <c>Absorbable</c> is false for what ClashWorks did not make: it is never merged with, taken in or deleted.
    /// <c>Needed</c> is what the clash and all services running through it need today; null when that is not known, then
    /// its box is kept.
    /// </summary>
    public sealed record Candidate<T>(T Element, Box3D? Box, bool TaggedForClash = false, bool Absorbable = true, Box3D? Needed = null);

    public readonly record struct Requirements(
        Box3D Required,
        double MergeGap,
        Sizing Sizing);

    /// <summary><c>Absorbed</c>: the other tasks or openings the planned one takes in; they are deleted on execution.</summary>
    public static (Candidate<T>? Match, Resolution Resolution, IReadOnlyList<Candidate<T>> Absorbed) Plan<T>(
        Requirements input, IEnumerable<Candidate<T>> candidates, Func<Candidate<T>?, bool> needsTypeOrLevelChange)
    {
        List<Candidate<T>> all = [.. candidates];
        Candidate<T>? match = SelectCandidate(input, all);
        bool needsCorrection = needsTypeOrLevelChange(match);
        bool tagged = match is { TaggedForClash: true };
        Resolution resolution = Resolve(input, match, needsCorrection);

        (List<Candidate<T>> absorbed, Box3D merged, bool oversized) = Absorb(input, resolution.EffectiveRequired,
            all.Where(other => !ReferenceEquals(other, match) && other.Absorbable && other.Box.HasValue
                // Taking in neighbours would redraw the match, which is not ours to redraw.
                && match is not { Absorbable: false }));
        if (absorbed.Count > 0)
        {
            ClashOpeningActionKind action = tagged ? ClashOpeningActionKind.Update : ClashOpeningActionKind.Merge;
            resolution = new Resolution(action, merged, Size(merged, input.Sizing), resolution.LeftOversized || oversized);
        }
        return (match, resolution, absorbed);
    }

    // Which of the others the planned task or opening takes in, and the box that holds them all together with the seed.
    private static (List<Candidate<T>> Absorbed, Box3D Merged, bool Oversized) Absorb<T>(Requirements input, Box3D seed, IEnumerable<Candidate<T>> others)
    {
        List<Candidate<T>> pool = [.. others];
        List<Candidate<T>> absorbed = [];
        Box3D merged = seed;
        bool anyOversized = false;
        // Each one taken in widens the reach, so the pool is searched again until nothing more is close.
        // Measured from the rounded size: that is what gets cut.
        while (pool.Find(other => ClashOpeningSizing.CanMergeInOpeningPlane(Size(merged, input.Sizing), other.Box!.Value, input.MergeGap)) is { } next)
        {
            _ = pool.Remove(next);
            absorbed.Add(next);
            (Box3D kept, bool oversized) = Keep(input, next);
            merged = merged.Union(kept);
            anyOversized |= oversized;
        }
        return (absorbed, merged, anyOversized);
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
            if (!covers && (!candidate.Absorbable || !ClashOpeningSizing.CanMergeInOpeningPlane(box, input.Required, input.MergeGap)))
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

    public static bool CanExpandForPipes(Box3D opening, IEnumerable<Box3D> pipes, (double Min, double Max) depth,
        double gap, double tolerance)
    {
        bool any = false;
        foreach (Box3D pipe in pipes)
        {
            if (!GoesThrough(pipe, depth, tolerance)
                || !ClashOpeningSizing.CanMergeInOpeningPlane(opening, pipe, gap))
            {
                return false;
            }
            any = true;
        }
        return any;
    }

    /// <summary>Whether a body still runs through an opening made for it: one that has moved away says nothing about its size.</summary>
    public static bool StandsIn(Box3D body, Box3D opening) =>
        ClashOpeningSizing.IsCentredOn(body, opening) && body.MinZ < opening.MaxZ && body.MaxZ > opening.MinZ;

    private static Resolution Resolve<T>(Requirements input, Candidate<T>? match, bool needsCorrection)
    {
        (Box3D kept, bool oversized) = match?.Box is null ? (input.Required, false) : Keep(input, match);
        Box3D effectiveRequired = ClashOpeningSizing.ComputeMergedRequired(kept, input.Required);
        ClashOpeningActionKind action = match is { TaggedForClash: true } ? ClashOpeningActionKind.Update
            : match?.Box is not null ? ClashOpeningActionKind.Merge : ClashOpeningActionKind.Create;
        var resolution = new Resolution(action, effectiveRequired, Size(effectiveRequired, input.Sizing), oversized);
        if (match?.Box is not { } box || !ClashOpeningSizing.Covers(box, effectiveRequired))
        {
            return resolution;
        }

        // Nothing left to change: the clash only needs its report entry.
        if (!needsCorrection && (match.Needed is null || oversized || ClashOpeningSizing.MatchesBox(box, resolution.Sized)))
        {
            return resolution with { Action = ClashOpeningActionKind.AlreadyCurrent, Sized = box };
        }

        // A covering one that only lacks the chosen type, level or size is corrected in place, not merged with.
        return resolution with { Action = ClashOpeningActionKind.Update };
    }

    // What an existing one brings into the plan: the box its services need now, or all it opens when that is not known or
    // it is larger by more than is corrected.
    private static (Box3D Box, bool Oversized) Keep<T>(Requirements input, Candidate<T> existing)
    {
        Box3D box = existing.Box!.Value;
        if (existing.Needed is not { } needed)
        {
            return (box, false);
        }
        Box3D required = needed.Union(input.Required);
        // The clash's own one that misses it is corrected whatever the difference.
        if (existing.TaggedForClash && !ClashOpeningSizing.Covers(box, required))
        {
            return (needed, false);
        }
        Box3D sized = Size(required, input.Sizing);
        double extraX = Math.Max(sized.MinX - box.MinX, box.MaxX - sized.MaxX);
        double extraY = Math.Max(sized.MinY - box.MinY, box.MaxY - sized.MaxY);
        // Too large by more than the merge gap: left at its size.
        bool oversized = Math.Max(extraX, extraY) > input.MergeGap + ClashOpeningSizing.Tolerance;
        return (oversized ? box.Union(needed) : needed, oversized);
    }

    private static Box3D Size(Box3D required, Sizing sizing) =>
        ClashOpeningSizing.Size(required, sizing.LevelElevation, sizing.SizeStep, sizing.ElevationStep, sizing.IsWall);
}
