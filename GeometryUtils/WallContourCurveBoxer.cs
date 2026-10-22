using Autodesk.Revit.DB;

namespace GeometryUtils;

public static class WallContourCurveBoxer
{
    public static IReadOnlyList<WallContourSourceSegment> BoxCurvedRuns(
        IReadOnlyList<WallContourSourceSegment> segments,
        double maxBulge,
        double minTurnSin,
        double tolerance)
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        if (segments.Count == 0)
        {
            return segments;
        }

        var result = new List<WallContourSourceSegment>(segments.Count);
        foreach (IGrouping<long, WallContourSourceSegment> group in segments.GroupBy(static segment => segment.SourceId))
        {
            List<WallContourSourceSegment> run = [.. group];

            if (run.Count < 2 || !IsConnectedChain(run, tolerance))
            {
                result.AddRange(run);
                continue;
            }

            result.AddRange(BoxRun(run, maxBulge, minTurnSin, tolerance));
        }

        return result;
    }

    private static bool IsConnectedChain(List<WallContourSourceSegment> run, double tolerance)
    {
        for (int index = 1; index < run.Count; index++)
        {
            if (run[index - 1].End.DistanceTo(run[index].Start) > tolerance)
            {
                return false;
            }
        }

        return true;
    }

    private static List<WallContourSourceSegment> BoxRun(
        List<WallContourSourceSegment> run,
        double maxBulge,
        double minTurnSin,
        double tolerance)
    {
        long sourceId = run[0].SourceId;
        double width = run[0].Width;
        XYZ chordStart = run[0].Start;
        XYZ chordEnd = run[^1].End;
        XYZ chord = chordEnd - chordStart;
        double chordLength = chord.GetLength();

        if (chordLength <= tolerance)
        {
            return run;
        }

        if (!TryEndTangents(run, tolerance, out XYZ startTangent, out XYZ endTangent))
        {
            return run;
        }

        bool cornerShaped = Math.Abs(PlanarMath.CrossZ(startTangent, endTangent)) >= minTurnSin
            && startTangent.DotProduct(endTangent) >= 0;

        return cornerShaped
            && TryTangentCorner(chordStart, startTangent, chordEnd, endTangent, tolerance, out XYZ corner)
            ? [
                new WallContourSourceSegment(sourceId, chordStart, corner, startTangent, width),
                new WallContourSourceSegment(sourceId, corner, chordEnd, endTangent, width)
            ]
            : BoxShallowArc(sourceId, width, run, chordStart, chordEnd, chord / chordLength, maxBulge);
    }

    private static bool TryDirection(WallContourSourceSegment segment, double tolerance, out XYZ direction)
    {
        XYZ delta = segment.End - segment.Start;
        double length = delta.GetLength();

        if (length <= tolerance)
        {
            direction = XYZ.Zero;
            return false;
        }

        direction = delta / length;
        return true;
    }

    private static bool TryEndTangents(
        List<WallContourSourceSegment> run,
        double tolerance,
        out XYZ startTangent,
        out XYZ endTangent)
    {
        startTangent = XYZ.Zero;
        endTangent = XYZ.Zero;

        if (!TryDirection(run[0], tolerance, out XYZ first)
            || !TryDirection(run[1], tolerance, out XYZ second)
            || !TryDirection(run[^1], tolerance, out XYZ last)
            || !TryDirection(run[^2], tolerance, out XYZ beforeLast))
        {
            return false;
        }

        startTangent = Rotate(first, -SignedTurn(first, second) * 0.5);
        endTangent = Rotate(last, SignedTurn(beforeLast, last) * 0.5);
        return true;
    }

    private static double SignedTurn(XYZ from, XYZ to) =>
        Math.Atan2(PlanarMath.CrossZ(from, to), from.DotProduct(to));

    private static XYZ Rotate(XYZ vector, double angle)
    {
        double cos = Math.Cos(angle);
        double sin = Math.Sin(angle);
        return new XYZ((vector.X * cos) - (vector.Y * sin), (vector.X * sin) + (vector.Y * cos), 0);
    }

    private static bool TryTangentCorner(
        XYZ start,
        XYZ startTangent,
        XYZ end,
        XYZ endTangent,
        double tolerance,
        out XYZ corner)
    {
        corner = XYZ.Zero;
        XYZ? hit = PlanarMath.LineIntersection(start, startTangent, end, endTangent, tolerance);

        if (hit is null)
        {
            return false;
        }

        corner = hit;
        return (corner - start).DotProduct(startTangent) > tolerance
            && (corner - end).DotProduct(endTangent) < -tolerance;
    }

    private static List<WallContourSourceSegment> BoxShallowArc(
        long sourceId,
        double width,
        List<WallContourSourceSegment> run,
        XYZ chordStart,
        XYZ chordEnd,
        XYZ chordDirection,
        double maxBulge)
    {
        XYZ normal = new(-chordDirection.Y, chordDirection.X, 0);
        double signedBulge = 0;

        foreach (WallContourSourceSegment segment in run)
        {
            double deviation = (segment.End - chordStart).DotProduct(normal);

            if (Math.Abs(deviation) > Math.Abs(signedBulge))
            {
                signedBulge = deviation;
            }
        }

        if (Math.Abs(signedBulge) <= maxBulge)
        {
            return [new WallContourSourceSegment(sourceId, chordStart, chordEnd, chordDirection, width)];
        }

        XYZ offset = normal * signedBulge;
        XYZ riserStart = chordStart + offset;
        XYZ riserEnd = chordEnd + offset;
        XYZ riserDirection = signedBulge >= 0 ? normal : normal.Negate();

        return
        [
            new WallContourSourceSegment(sourceId, chordStart, riserStart, riserDirection, width),
            new WallContourSourceSegment(sourceId, riserStart, riserEnd, chordDirection, width),
            new WallContourSourceSegment(sourceId, riserEnd, chordEnd, riserDirection.Negate(), width)
        ];
    }
}
