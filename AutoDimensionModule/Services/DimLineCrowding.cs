using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class DimLineCrowding
{
    private const double MinDistanceMm = 250;
    private const double MaxDistanceMm = 750;

    internal static List<DimLine> Apply(IReadOnlyList<DimLine> lines, IReadOnlyList<PlanWallAxes.Axis> walls)
        => [.. lines.Select(line => Apply(line, lines, walls))];

    internal static DimLine Apply(DimLine line, IReadOnlyList<DimLine> lines, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        if (line.Score is not DimLineScore score)
        {
            return line;
        }

        double crowding = Measure(line, lines, walls);
        int crossings = CountCrossings(line, lines);
        return Math.Abs(crowding - score.Crowding) < 1e-9 && crossings == score.LineCrossings
            ? line
            : line with { Score = score with { Crowding = crowding, LineCrossings = crossings } };
    }

    internal static int CountCrossings(DimLine line, IReadOnlyList<DimLine> lines)
    {
        LabelPoint start = PointAt(line, line.AlongMin);
        LabelPoint span = PointAt(line, line.AlongMax) - start;
        double tolerance = UnitManager.MmToFoot(DimensionThresholds.CornerJoinMm);
        int count = 0;
        foreach (DimLine other in lines)
        {
            if (other.TraceId == line.TraceId)
            {
                continue;
            }

            LabelPoint otherStart = PointAt(other, other.AlongMin);
            LabelPoint otherSpan = PointAt(other, other.AlongMax) - otherStart;
            double cross = Cross(span, otherSpan);
            if (Math.Abs(cross) <= 1e-9)
            {
                continue;
            }

            // Strictly inside both segments: lines meeting end to end at a corner do not cross.
            LabelPoint offset = otherStart - start;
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
    {
        HashSet<long> own = line.BoundaryRawIds;
        double worst = 0;
        foreach (LabelPoint center in TextCenters(line))
        {
            double open = 1;
            foreach (DimLine other in lines)
            {
                if (other.TraceId == line.TraceId)
                {
                    continue;
                }

                open *= 1 - Weight(Distance(center, other));
            }

            foreach (PlanWallAxes.Axis wall in walls)
            {
                if (own.Contains(wall.HostId))
                {
                    continue;
                }

                open *= 1 - Weight(Distance(center, wall));
            }

            worst = Math.Max(worst, 1 - open);
        }

        return worst;
    }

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

    private static double Distance(LabelPoint point, DimLine line)
        => Distance(point, PointAt(line, line.AlongMin), PointAt(line, line.AlongMax));

    private static double Distance(LabelPoint point, PlanWallAxes.Axis wall)
    {
        var start = new LabelPoint(wall.Start.X, wall.Start.Y);
        var end = new LabelPoint(start.X + (wall.Direction.X * wall.Length), start.Y + (wall.Direction.Y * wall.Length));
        return Math.Max(0, Distance(point, start, end) - wall.HalfWidth);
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
