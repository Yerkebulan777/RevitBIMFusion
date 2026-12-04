namespace ClashWorksModule.Core;

internal static class ClashOpeningSizing
{
    public const double Tolerance = 1e-6;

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

    /// <summary>Round cut: the square around the box centre with the larger side, so the circle's diameter covers both axes.</summary>
    public static Box3D Square(Box3D box)
    {
        double half = Math.Max(box.MaxX - box.MinX, box.MaxY - box.MinY) / 2;
        double centerX = (box.MinX + box.MaxX) / 2;
        double centerY = (box.MinY + box.MaxY) / 2;
        return box with { MinX = centerX - half, MaxX = centerX + half, MinY = centerY - half, MaxY = centerY + half };
    }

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

    public static Box3D ComputeMergedRequired(Box3D existingBox, Box3D newRequired, double minDepth, double maxDepth) => new(
        Math.Min(existingBox.MinX, newRequired.MinX),
        Math.Min(existingBox.MinY, newRequired.MinY),
        minDepth,
        Math.Max(existingBox.MaxX, newRequired.MaxX),
        Math.Max(existingBox.MaxY, newRequired.MaxY),
        maxDepth);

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

    private static double RoundUp(double value, double step) =>
        Math.Max(step, Math.Ceiling((value - Tolerance) / step) * step);
}
