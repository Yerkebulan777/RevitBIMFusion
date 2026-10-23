using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class DimLineCrowding
{
    private const double MinDistanceMm = 250;
    private const double MaxDistanceMm = 750;

    internal static double ReachFt => UnitManager.MmToFoot(MaxDistanceMm);

    internal readonly record struct Segment(int TraceId, LabelPoint Start, LabelPoint End);

    internal static List<DimLine> Apply(IReadOnlyList<DimLine> lines, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        Segment[] segments = ToSegments(lines);
        return [.. lines.Select(line => Apply(line, segments, walls))];
    }

    internal static DimLine Apply(DimLine line, IReadOnlyList<DimLine> lines, IReadOnlyList<PlanWallAxes.Axis> walls)
        => Apply(line, ToSegments(lines), walls);

    internal static DimLine Apply(DimLine line, IReadOnlyList<Segment> others, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        if (line.Score is not DimLineScore score)
        {
            return line;
        }

        double crowding = Measure(line, others, walls);
        int crossings = CountCrossings(ToSegment(line), others);
        return Math.Abs(crowding - score.Crowding) < 1e-9 && crossings == score.LineCrossings
            ? line
            : line with { Score = score with { Crowding = crowding, LineCrossings = crossings } };
    }

    internal static Segment[] ToSegments(IReadOnlyList<DimLine> lines) => [.. lines.Select(ToSegment)];

    internal static Segment ToSegment(DimLine line) => new(line.TraceId, PointAt(line, line.AlongMin), PointAt(line, line.AlongMax));

    internal static int CountCrossings(DimLine line, IReadOnlyList<DimLine> lines) => CountCrossings(ToSegment(line), ToSegments(lines));

    private static int CountCrossings(Segment line, IReadOnlyList<Segment> others)
    {
        LabelPoint span = line.End - line.Start;
        double tolerance = UnitManager.MmToFoot(DimensionThresholds.CornerJoinMm);
        int count = 0;
        foreach (Segment other in others)
        {
            if (other.TraceId == line.TraceId)
            {
                continue;
            }

            LabelPoint otherSpan = other.End - other.Start;
            double cross = Cross(span, otherSpan);
            if (Math.Abs(cross) <= 1e-9)
            {
                continue;
            }

            // Strictly inside both segments: lines meeting end to end at a corner do not cross.
            LabelPoint offset = other.Start - line.Start;
            double along = Cross(offset, otherSpan) / cross * span.Length;
            double otherAlong = Cross(offset, span) / cross * otherSpan.Length;
            if (along > tolerance && along < span.Length - tolerance
                && otherAlong > tolerance && otherAlong < otherSpan.Length - tolerance)
            {
                count++;
            }
        }

        return count;
    }

    private static double Cross(LabelPoint left, LabelPoint right) => (left.X * right.Y) - (left.Y * right.X);

    internal static double Measure(DimLine line, IReadOnlyList<DimLine> lines, IReadOnlyList<PlanWallAxes.Axis> walls)
        => Measure(line, ToSegments(lines), walls);

    private static double Measure(DimLine line, IReadOnlyList<Segment> others, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        HashSet<long> own = line.BoundaryRawIds;
        Segment self = ToSegment(line);
        Segment[] obstacles = [.. others.Where(other => other.TraceId != line.TraceId && !IsSameAxis(self, other))];
        double reach = ReachFt;
        double worst = 0;
        foreach (LabelPoint center in TextCenters(line))
        {
            double open = 1;
            foreach (Segment other in obstacles)
            {
                if (IsNear(center, other.Start, other.End, reach))
                {
                    open *= 1 - Weight(Distance(center, other.Start, other.End));
                }
            }

            foreach (PlanWallAxes.Axis wall in walls)
            {
                if (own.Contains(wall.HostId))
                {
                    continue;
                }

                var start = new LabelPoint(wall.Start.X, wall.Start.Y);
                var end = new LabelPoint(start.X + (wall.Direction.X * wall.Length), start.Y + (wall.Direction.Y * wall.Length));
                if (IsNear(center, start, end, reach + wall.HalfWidth))
                {
                    open *= 1 - Weight(Math.Max(0, Distance(center, start, end) - wall.HalfWidth));
                }
            }

            // One obstacle at or inside MinDistanceMm already gives the maximum.
            if (open <= 0)
            {
                return 1;
            }

            worst = Math.Max(worst, 1 - open);
        }

        return worst;
    }

    // A parallel line on the same axis is a merge or duplicate partner, not an obstacle for the text.
    internal static bool IsSameAxis(Segment line, Segment other)
    {
        LabelPoint span = line.End - line.Start;
        LabelPoint otherSpan = other.End - other.Start;
        double length = span.Length;
        double otherLength = otherSpan.Length;
        if (length <= 1e-9 || otherLength <= 1e-9 || Math.Abs(Cross(span, otherSpan)) > 1e-3 * length * otherLength)
        {
            return false;
        }

        LabelPoint axis = span * (1 / length);
        double perpTolerance = UnitManager.MmToFoot(DimPairScore.BestPairGapMm);
        if (Math.Abs(Cross(axis, other.Start - line.Start)) > perpTolerance || Math.Abs(Cross(axis, other.End - line.Start)) > perpTolerance)
        {
            return false;
        }

        double first = axis.Dot(other.Start - line.Start);
        double second = axis.Dot(other.End - line.Start);
        double gap = Math.Max(Math.Min(first, second) - length, -Math.Max(first, second));
        return gap <= UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);
    }

    private static bool IsNear(LabelPoint point, LabelPoint start, LabelPoint end, double pad)
        => point.X >= Math.Min(start.X, end.X) - pad && point.X <= Math.Max(start.X, end.X) + pad
            && point.Y >= Math.Min(start.Y, end.Y) - pad && point.Y <= Math.Max(start.Y, end.Y) + pad;

    private static IEnumerable<LabelPoint> TextCenters(DimLine line)
    {
        IReadOnlyList<double> references = line.ReferenceAlongFt;
        if (references.Count >= 2)
        {
            for (int i = 1; i < references.Count; i++)
            {
                yield return PointAt(line, (references[i - 1] + references[i]) / 2);
            }

            yield break;
        }

        yield return PointAt(line, (line.AlongMin + line.AlongMax) / 2);
    }

    private static LabelPoint PointAt(DimLine line, double along)
    {
        var point = RoomLineCornerJoin.GetPointAt(line.Span, along);
        return new(point.X, point.Y);
    }

    private static double Distance(LabelPoint point, LabelPoint start, LabelPoint end)
    {
        LabelPoint span = end - start;
        double lengthSquared = span.Dot(span);
        double along = lengthSquared <= 1e-12 ? 0 : Math.Max(0, Math.Min(1, (point - start).Dot(span) / lengthSquared));
        return (point - (start + (span * along))).Length;
    }

    private static double Weight(double distanceFt)
    {
        double millimeters = UnitManager.FootToMm(Math.Max(0, distanceFt));
        return 1 - DimLineScore.NormalizeRange(
            millimeters,
            MinDistanceMm,
            MaxDistanceMm);
    }
}
