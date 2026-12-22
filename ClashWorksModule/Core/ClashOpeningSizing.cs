namespace ClashWorksModule.Core;

internal static class ClashOpeningSizing
{
    public const double Tolerance = 1e-6;

    public const int MaxClashDiagonalMm = 1500;

    // The opening or task that gets placed: clearance, rounding, merging and a link's task are all in it.
    public const int MaxOpeningDiagonalMm = 3000;

    // An opening larger than needed by more than this on any side is left as it is.
    public const int MaxCorrectionMm = 150;

    /// <summary>The diagonal in the opening plane; the depth through the host does not count.</summary>
    public static bool ExceedsDiagonal(Box3D box, int maxMm, double feetPerMm)
    {
        double width = box.MaxX - box.MinX;
        double height = box.MaxY - box.MinY;
        return Math.Sqrt(width * width + height * height) > maxMm * feetPerMm + Tolerance;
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

    /// <summary>The value rounded up to the next multiple of the step, as the opening sizes are.</summary>
    public static double RoundUp(double value, double step) =>
        Math.Max(step, Math.Ceiling((value - Tolerance) / step) * step);

    public static bool Covers(Box3D outer, Box3D inner) =>
        outer.MinX <= inner.MinX + Tolerance && outer.MaxX >= inner.MaxX - Tolerance
        && outer.MinY <= inner.MinY + Tolerance && outer.MaxY >= inner.MaxY - Tolerance
        && outer.MinZ <= inner.MinZ + Tolerance && outer.MaxZ >= inner.MaxZ - Tolerance;

    /// <summary>Whether two boxes share a volume; touching faces do not count.</summary>
    public static bool Overlaps(Box3D first, Box3D second) =>
        first.MinX < second.MaxX - Tolerance && first.MaxX > second.MinX + Tolerance
        && first.MinY < second.MaxY - Tolerance && first.MaxY > second.MinY + Tolerance
        && first.MinZ < second.MaxZ - Tolerance && first.MaxZ > second.MinZ + Tolerance;

    public static bool MatchesBox(Box3D first, Box3D second) =>
        Math.Abs(first.MinX - second.MinX) <= Tolerance
        && Math.Abs(first.MaxX - second.MaxX) <= Tolerance
        && Math.Abs(first.MinY - second.MinY) <= Tolerance
        && Math.Abs(first.MaxY - second.MaxY) <= Tolerance
        && Math.Abs(first.MinZ - second.MinZ) <= Tolerance
        && Math.Abs(first.MaxZ - second.MaxZ) <= Tolerance;

    /// <summary>Whether the middle of a box, along the axis through the host, lies between the host faces.</summary>
    public static bool IsCentredInDepth(Box3D box, (double Min, double Max) depth)
    {
        double centre = (box.MinZ + box.MaxZ) / 2;
        return centre >= depth.Min - Tolerance && centre <= depth.Max + Tolerance;
    }

    /// <summary>Whether the centre of a box, in the opening plane, lies within another one: a host, a task or an opening.</summary>
    public static bool IsCentredOn(Box3D box, Box3D other)
    {
        double x = (box.MinX + box.MaxX) / 2;
        double y = (box.MinY + box.MaxY) / 2;
        return x >= other.MinX - Tolerance && x <= other.MaxX + Tolerance
            && y >= other.MinY - Tolerance && y <= other.MaxY + Tolerance;
    }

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
    /// have a greater depth than the newly measured clash.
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
