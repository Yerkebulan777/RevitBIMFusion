namespace ClashWorksModule.Core;

/// <summary>A circle in the opening plane: its centre in the opening axes and its radius.</summary>
internal readonly record struct ClashOpeningCircle(double CenterX, double CenterY, double Radius)
{
    /// <summary>The circle inscribed in a box with equal sides in the opening plane.</summary>
    public static ClashOpeningCircle InscribedIn(Box3D square) => new(
        (square.MinX + square.MaxX) / 2,
        (square.MinY + square.MaxY) / 2,
        (square.MaxX - square.MinX) / 2);
}

/// <summary>How a straight pipe's axis moves across the host: its X and Y drift between the host faces and the cosine of its tilt.</summary>
internal readonly record struct ClashOpeningPipeDrift(double X, double Y, double CosTilt);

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

    /// <summary>Equal sides in the opening plane: only then a round cut of that diameter is allowed.</summary>
    public static bool IsSquareInPlane(Box3D box) =>
        Math.Abs((box.MaxX - box.MinX) - (box.MaxY - box.MinY)) <= Tolerance;

    /// <summary>The circle inscribed in the square <paramref name="sized"/> covers a lone pipe with its clearance at both host faces.</summary>
    public static bool AllowsRound(Box3D sized, Box3D required, ClashOpeningPipeDrift drift)
    {
        if (!IsSquareInPlane(sized))
        {
            return false;
        }
        return CircleCoversPipe(required, drift, ClashOpeningCircle.InscribedIn(sized));
    }

    /// <summary>
    /// The <paramref name="circle"/> covers a lone pipe with its clearance at both host faces.
    /// The axis crosses the host at the centre of <paramref name="required"/> and drifts by ±drift/2 to the faces; the section
    /// half-size is the narrower side of <paramref name="required"/> less the drift, stretched by the tilt to the ellipse
    /// semi-major. A slope along one axis keeps round; a diagonal skew reaching the box corners does not.
    /// </summary>
    public static bool CircleCoversPipe(Box3D required, ClashOpeningPipeDrift drift, ClashOpeningCircle circle) =>
        PipeRadius(required, drift, circle.CenterX, circle.CenterY) <= circle.Radius + Tolerance;

    /// <summary>The <paramref name="circle"/> contains the whole in-plane rectangle of <paramref name="box"/>: its farthest corner is inside.</summary>
    public static bool CircleCoversRectangle(Box3D box, ClashOpeningCircle circle) =>
        FarthestCorner(box, circle) <= circle.Radius + Tolerance;

    /// <summary>The <paramref name="circle"/> holds what the clash needs in the opening plane: a lone pipe's section, or the whole rectangle.</summary>
    public static bool CircleCoversRequired(Box3D required, ClashOpeningPipeDrift? drift, ClashOpeningCircle circle) =>
        RequiredCircleRadius(required, drift, circle) <= circle.Radius + Tolerance;

    /// <summary>
    /// The circle of a round task, bounded by the square <paramref name="existing"/>, covers the clash: in the opening
    /// plane and along the host.
    /// </summary>
    public static bool CircleCoversClash(Box3D existing, Box3D required, ClashOpeningPipeDrift? drift) =>
        CircleCoversRequired(required, drift, ClashOpeningCircle.InscribedIn(existing)) && CoversDepth(existing, required);

    /// <summary>Along the host: the opening reaches through the whole depth the clash needs.</summary>
    public static bool CoversDepth(Box3D outer, Box3D inner) =>
        outer.MinZ <= inner.MinZ + Tolerance && outer.MaxZ >= inner.MaxZ - Tolerance;

    /// <summary>
    /// The radius a circle needs at the centre of <paramref name="existing"/> to cover the clash, so a round task keeps its
    /// centre and is only grown. A lone pipe is held by its section at both faces; anything else needs the whole rectangle.
    /// </summary>
    public static double RequiredCircleRadius(Box3D required, ClashOpeningPipeDrift? drift, ClashOpeningCircle existing) =>
        drift is { CosTilt: > Tolerance } pipe
            ? PipeRadius(required, pipe, existing.CenterX, existing.CenterY)
            : FarthestCorner(required, existing);

    // The radius a circle needs at (centerX, centerY) for a lone pipe's section at both host faces; infinite when the pipe runs along the opening plane.
    private static double PipeRadius(Box3D required, ClashOpeningPipeDrift drift, double centerX, double centerY)
    {
        if (drift.CosTilt <= Tolerance)
        {
            return double.PositiveInfinity;
        }
        double sectionHalf = Math.Min(
            required.MaxX - required.MinX - Math.Abs(drift.X),
            required.MaxY - required.MinY - Math.Abs(drift.Y)) / 2;
        double offsetX = (required.MinX + required.MaxX) / 2 - centerX;
        double offsetY = (required.MinY + required.MaxY) / 2 - centerY;
        double reach = Math.Max(
            Math.Sqrt(Square(offsetX + drift.X / 2) + Square(offsetY + drift.Y / 2)),
            Math.Sqrt(Square(offsetX - drift.X / 2) + Square(offsetY - drift.Y / 2)));
        return reach + sectionHalf / drift.CosTilt;
    }

    // How far the farthest corner of the box's in-plane rectangle lies from the circle's centre.
    private static double FarthestCorner(Box3D box, ClashOpeningCircle circle)
    {
        double dx = Math.Max(Math.Abs(box.MinX - circle.CenterX), Math.Abs(box.MaxX - circle.CenterX));
        double dy = Math.Max(Math.Abs(box.MinY - circle.CenterY), Math.Abs(box.MaxY - circle.CenterY));
        return Math.Sqrt(Square(dx) + Square(dy));
    }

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

    private static double Square(double value) => value * value;
}
