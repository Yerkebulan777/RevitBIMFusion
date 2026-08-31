using Autodesk.Revit.DB;

namespace GeometryUtils;

/// <summary>
/// Тонкие стены (обшивка) не задают направление контура: их ось приводится
/// к ближайшей стене ≥ minGuideWidth, если параллельны в пределах maxParallelSin.
/// </summary>
public static class WallContourThickGuide
{
    public static IReadOnlyList<WallContourSourceSegment> AlignThinToThick(
        IReadOnlyList<WallContourSourceSegment> segments,
        double minGuideWidth,
        double maxPerpendicularGap,
        double maxParallelSin,
        double maxAxialGap)
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        if (segments.Count == 0)
        {
            return segments;
        }

        var aligned = new List<WallContourSourceSegment>(segments.Count);

        foreach (WallContourSourceSegment segment in segments)
        {
            if (segment.Width <= 0 || segment.Width >= minGuideWidth)
            {
                aligned.Add(segment);
                continue;
            }

            if (!TryFindThickGuide(
                    segment,
                    segments,
                    minGuideWidth,
                    maxPerpendicularGap,
                    maxParallelSin,
                    maxAxialGap,
                    out XYZ guideDirection))
            {
                aligned.Add(segment);
                continue;
            }

            XYZ direction = segment.WallDirection.DotProduct(guideDirection) < 0
                ? guideDirection.Negate()
                : guideDirection;
            aligned.Add(segment with { WallDirection = direction });
        }

        return aligned;
    }

    private static bool TryFindThickGuide(
        WallContourSourceSegment thin,
        IReadOnlyList<WallContourSourceSegment> segments,
        double minGuideWidth,
        double maxPerpendicularGap,
        double maxParallelSin,
        double maxAxialGap,
        out XYZ guideDirection)
    {
        guideDirection = XYZ.Zero;
        double bestWidth = minGuideWidth;
        double bestLength = -1;
        bool found = false;

        foreach (WallContourSourceSegment thick in segments)
        {
            if (thick.SourceId == thin.SourceId
                || thick.Width < minGuideWidth
                || !SegmentMergePredicate.AreParallel(thin.WallDirection, thick.WallDirection, maxParallelSin))
            {
                continue;
            }

            XYZ thickDelta = thick.End - thick.Start;
            double thickLength = thickDelta.GetLength();
            if (thickLength <= 1e-9)
            {
                continue;
            }

            XYZ thickDir = thickDelta / thickLength;
            if (!LiesAlong(thin, thick.Start, thickDir, thickLength, maxPerpendicularGap, maxAxialGap))
            {
                continue;
            }

            if (!found || thick.Width > bestWidth || (thick.Width == bestWidth && thickLength > bestLength))
            {
                found = true;
                bestWidth = thick.Width;
                bestLength = thickLength;
                guideDirection = thick.WallDirection.GetLength() <= 1e-9 ? thickDir : thick.WallDirection.Normalize();
            }
        }

        return found;
    }

    private static bool LiesAlong(
        WallContourSourceSegment thin,
        XYZ origin,
        XYZ direction,
        double length,
        double maxPerpendicularGap,
        double maxAxialGap)
    {
        XYZ deltaStart = thin.Start - origin;
        XYZ deltaEnd = thin.End - origin;
        if (Math.Max(Math.Abs(PlanarMath.CrossZ(deltaStart, direction)), Math.Abs(PlanarMath.CrossZ(deltaEnd, direction)))
            > maxPerpendicularGap)
        {
            return false;
        }

        double alongStart = deltaStart.DotProduct(direction);
        double alongEnd = deltaEnd.DotProduct(direction);
        return SegmentMergePredicate.AlongConnected(
            0,
            length,
            Math.Min(alongStart, alongEnd),
            Math.Max(alongStart, alongEnd),
            maxAxialGap);
    }
}
