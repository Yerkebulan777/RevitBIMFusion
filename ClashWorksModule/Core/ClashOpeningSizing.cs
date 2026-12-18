namespace ClashWorksModule.Core;

internal static class ClashOpeningSizing
{
    public const double Tolerance = 1e-6;

    public const int MaxClashDiagonalMm = 1500;

    public static bool ExceedsClashDiagonal(Box3D body, double feetPerMm)
    {
        double width = body.MaxX - body.MinX;
        double height = body.MaxY - body.MinY;
        return Math.Sqrt(width * width + height * height) > MaxClashDiagonalMm * feetPerMm + Tolerance;
    }

    public static Box3D Size(Box3D required, double levelElevation, double sizeStep, double elevationStep, bool isWall)
    {
        double centerX = (required.MinX + required.MaxX) / 2;
        double centerY = (required.MinY + required.MaxY) / 2;
        double width = RoundUp(required.MaxX - required.MinX, sizeStep);
        double height = RoundUp(required.MaxY - required.MinY, sizeStep);
        double bottom = centerY - height / 2;
        double farFace = required.MaxZ;
        if (elevationStep > 0 && isWall)
        {
            bottom = Snap(bottom, levelElevation, elevationStep);
            if (bottom > required.MinY + Tolerance)
            {
                bottom -= elevationStep;
            }
            height = RoundUp(Math.Max(height, required.MaxY - bottom), sizeStep);
        }
        else if (elevationStep > 0)
        {
            farFace = Snap(farFace, levelElevation, elevationStep);
            if (farFace < required.MaxZ - Tolerance)
            {
                farFace += elevationStep;
            }
        }

        return new Box3D(centerX - width / 2, bottom, required.MinZ, centerX + width / 2, bottom + height, farFace);
    }

    /// <summary>
    /// The host's depth widened over every candidate depth that adjoins it. Repeated until nothing joins, so a chain of
    /// candidates joins whatever the order of the list.
    /// </summary>
    public static (double Min, double Max) MergeAdjoining((double Min, double Max) depth, IEnumerable<(double Min, double Max)> candidates) =>
        MergeAdjoining(depth, candidates, Adjoins);

    internal static (double Min, double Max) MergeAdjoining(
        (double Min, double Max) depth,
        IEnumerable<(double Min, double Max)> candidates,
        Func<(double Min, double Max), (double Min, double Max), bool> adjoins)
    {
        List<(double Min, double Max)> pending = [.. candidates];
        bool grew = true;
        while (grew)
        {
            grew = false;
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                if (adjoins(depth, pending[i]))
                {
                    depth = (Math.Min(depth.Min, pending[i].Min), Math.Max(depth.Max, pending[i].Max));
                    pending.RemoveAt(i);
                    grew = true;
                }
            }
        }
        return depth;
    }

    // TODO(human): decide when a host joins the stack. Both ranges are along the depth axis in feet.
    public static bool Adjoins((double Min, double Max) stack, (double Min, double Max) candidate) => false;

    /// <summary>The value rounded up to the next multiple of the step, as the opening sizes are.</summary>
    public static double RoundUp(double value, double step) =>
        Math.Max(step, Math.Ceiling((value - Tolerance) / step) * step);

    public static bool Covers(Box3D outer, Box3D inner) =>
        outer.MinX <= inner.MinX + Tolerance && outer.MaxX >= inner.MaxX - Tolerance
        && outer.MinY <= inner.MinY + Tolerance && outer.MaxY >= inner.MaxY - Tolerance
        && outer.MinZ <= inner.MinZ + Tolerance && outer.MaxZ >= inner.MaxZ - Tolerance;

    public static bool MatchesBox(Box3D first, Box3D second) =>
        Math.Abs(first.MinX - second.MinX) <= Tolerance
        && Math.Abs(first.MaxX - second.MaxX) <= Tolerance
        && Math.Abs(first.MinY - second.MinY) <= Tolerance
        && Math.Abs(first.MaxY - second.MaxY) <= Tolerance
        && Math.Abs(first.MinZ - second.MinZ) <= Tolerance
        && Math.Abs(first.MaxZ - second.MaxZ) <= Tolerance;

    public static bool CanMergeInOpeningPlane(Box3D first, Box3D second, double maxGap)
    {
        double gapX = Math.Max(0, Math.Max(first.MinX - second.MaxX, second.MinX - first.MaxX));
        double gapY = Math.Max(0, Math.Max(first.MinY - second.MaxY, second.MinY - first.MaxY));
        bool depthOverlaps = first.MinZ <= second.MaxZ + Tolerance && second.MinZ <= first.MaxZ + Tolerance;
        return depthOverlaps && gapX <= maxGap + Tolerance && gapY <= maxGap + Tolerance;
    }

    public static double SquaredDistanceInOpeningPlane(Box3D first, Box3D second)
    {
        double dx = Math.Max(0, Math.Max(first.MinX - second.MaxX, second.MinX - first.MaxX));
        double dy = Math.Max(0, Math.Max(first.MinY - second.MaxY, second.MinY - first.MaxY));
        return (dx * dx) + (dy * dy);
    }

    public static Box3D ExpandWithClearance(Box3D body, double clearance, double minDepth, double maxDepth) => new(
        body.MinX - clearance,
        body.MinY - clearance,
        minDepth,
        body.MaxX + clearance,
        body.MaxY + clearance,
        maxDepth);

    /// <summary>
    /// The box a merged task has to open: the union on every axis. The depth is never narrowed, because the task may
    /// pass adjoining hosts that another clash's plan does not see (see <see cref="MergeAdjoining(ValueTuple{double, double}, IEnumerable{ValueTuple{double, double}})"/>).
    /// </summary>
    public static Box3D ComputeMergedRequired(Box3D existingBox, Box3D newRequired) =>
        existingBox.Union(newRequired);

    public static IReadOnlyList<string> ParseStoredPairs(string? stored) =>
        string.IsNullOrWhiteSpace(stored)
            ? []
            : stored!.Split(["\n\n"], StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Trim())
                .Where(trimmed => trimmed.Length > 0)
                .ToArray();

    public static string FormatStoredPairs(IEnumerable<string> pairs)
    {
        IEnumerable<string> nonEmpty = pairs
            .Where(pair => !string.IsNullOrWhiteSpace(pair))
            .Select(pair => pair.Trim());
        return string.Join("\n\n", nonEmpty.Distinct(StringComparer.Ordinal));
    }

    private static double Snap(double elevation, double level, double step) =>
        level + Math.Round((elevation - level) / step) * step;
}
