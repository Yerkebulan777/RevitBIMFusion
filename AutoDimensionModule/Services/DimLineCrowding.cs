using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class DimLineCrowding
{
    private const double MinDistanceMm = 250;
    private const double MaxDistanceMm = 1500;

    // A parallel line this close to the axis is a merge or duplicate partner, not an obstacle for the text.
    private const double SameAxisPerpMm = 150;

    internal readonly record struct PreparedLine(DimLine Line, LabelPoint[] Centers, double[]?[] WallFactors);

    internal static double ReachFt => UnitManager.MmToFoot(MaxDistanceMm);

    internal static List<DimLine> RecalculateCrowdingAndCrossings(IReadOnlyList<DimLine> lines, IReadOnlyList<PlanWallAxes.Axis> walls)
        => [.. lines.Select(line => RecalculateCrowdingAndCrossings(line, lines, walls))];

    internal static DimLine RecalculateCrowdingAndCrossings(DimLine line, IReadOnlyList<DimLine> lines, IReadOnlyList<PlanWallAxes.Axis> walls)
        => line.Score is null ? line : RecalculateCrowdingAndCrossings(Prepare(line, walls), lines);

    internal static DimLine RecalculateCrowdingAndCrossings(PreparedLine prepared, IReadOnlyList<DimLine> lines)
    {
        DimLine line = prepared.Line;
        if (line.Score is not DimLineScore score)
        {
            return line;
        }

        double crowding = Measure(prepared, lines);
        int crossings = CountCrossings(line, lines);
        return Math.Abs(crowding - score.Crowding) < 1e-9 && crossings == score.LineCrossings
            ? line
            : line with { Score = score with { Crowding = crowding, LineCrossings = crossings } };
    }

    internal static PreparedLine Prepare(DimLine line, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        LabelPoint[] centers = BuildTextCenters(line);
        double[]?[] wallFactors = BuildWallFactors(line, centers, walls);
        return new(line, centers, wallFactors);
    }

    internal static int CountCrossings(DimLine line, IReadOnlyList<DimLine> lines)
    {
        LabelPoint start = PointAt(line, line.AlongMin);
        LabelPoint span = PointAt(line, line.AlongMax) - start;
        double spanLength = span.Length;
        double tolerance = UnitManager.MmToFoot(DimensionThresholds.CornerJoinMm);
        int count = 0;
        for (int i = 0; i < lines.Count; i++)
        {
            DimLine other = lines[i];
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
            double otherLength = otherSpan.Length;
            double along = Cross(offset, otherSpan) / cross * spanLength;
            double otherAlong = Cross(offset, span) / cross * otherLength;
            if (along > tolerance && along < spanLength - tolerance
                && otherAlong > tolerance && otherAlong < otherLength - tolerance)
            {
                count++;
            }
        }

        return count;
    }

    private static double Cross(LabelPoint left, LabelPoint right) => (left.X * right.Y) - (left.Y * right.X);

    internal static double Measure(DimLine line, IReadOnlyList<DimLine> lines, IReadOnlyList<PlanWallAxes.Axis> walls)
        => Measure(Prepare(line, walls), lines);

    internal static double Measure(PreparedLine prepared, IReadOnlyList<DimLine> lines)
    {
        DimLine line = prepared.Line;
        var obstacles = new List<(LabelPoint Start, LabelPoint End)>();
        for (int i = 0; i < lines.Count; i++)
        {
            DimLine other = lines[i];
            if (other.TraceId != line.TraceId && IsObstacle(line, other))
            {
                obstacles.Add((PointAt(other, other.AlongMin), PointAt(other, other.AlongMax)));
            }
        }

        double reach = ReachFt;
        double worst = 0;
        for (int c = 0; c < prepared.Centers.Length; c++)
        {
            LabelPoint center = prepared.Centers[c];
            double open = 1;
            for (int i = 0; i < obstacles.Count; i++)
            {
                (LabelPoint start, LabelPoint end) = obstacles[i];
                if (IsNear(center, start, end, reach))
                {
                    open *= 1 - Weight(Distance(center, start, end));
                }
            }

            double[]? wallFactors = prepared.WallFactors[c];
            if (wallFactors is not null)
            {
                for (int i = 0; i < wallFactors.Length; i++)
                {
                    open *= wallFactors[i];
                }
            }

            // One obstacle at or inside MinDistanceMm already gives the maximum.
            if (open <= 0)
            {
                return -1;
            }

            worst = Math.Max(worst, 1 - open);
        }

        return 1 - (2 * worst);
    }

    private static double[]?[] BuildWallFactors(DimLine line, LabelPoint[] centers, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        var factors = new double[]?[centers.Length];
        if (walls.Count == 0 || centers.Length == 0)
        {
            return factors;
        }

        double reach = ReachFt;
        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        for (int i = 0; i < centers.Length; i++)
        {
            LabelPoint center = centers[i];
            minX = Math.Min(minX, center.X);
            maxX = Math.Max(maxX, center.X);
            minY = Math.Min(minY, center.Y);
            maxY = Math.Max(maxY, center.Y);
        }

        minX -= reach;
        maxX += reach;
        minY -= reach;
        maxY += reach;
        HashSet<long>? own = null;
        List<(LabelPoint Start, LabelPoint End)>? nearbyWalls = null;
        for (int i = 0; i < walls.Count; i++)
        {
            PlanWallAxes.Axis wall = walls[i];
            var start = new LabelPoint(wall.Start.X, wall.Start.Y);
            var end = new LabelPoint(start.X + (wall.Direction.X * wall.Length), start.Y + (wall.Direction.Y * wall.Length));
            if (Math.Max(start.X, end.X) < minX || Math.Min(start.X, end.X) > maxX
                || Math.Max(start.Y, end.Y) < minY || Math.Min(start.Y, end.Y) > maxY)
            {
                continue;
            }

            own ??= line.BoundaryRawIds;
            if (own.Contains(wall.HostId))
            {
                continue;
            }

            nearbyWalls ??= [];
            nearbyWalls.Add((start, end));
        }

        if (nearbyWalls is null)
        {
            return factors;
        }

        var buffer = new List<double>();
        for (int c = 0; c < centers.Length; c++)
        {
            LabelPoint center = centers[c];
            buffer.Clear();
            for (int i = 0; i < nearbyWalls.Count; i++)
            {
                (LabelPoint start, LabelPoint end) = nearbyWalls[i];
                if (IsNear(center, start, end, reach))
                {
                    buffer.Add(1 - Weight(Distance(center, start, end)));
                }
            }

            factors[c] = buffer.Count == 0 ? null : [.. buffer];
        }

        return factors;
    }

    // Only a line inside this line's along range crowds its text; ends touching at a corner do not.
    private static bool IsObstacle(DimLine line, DimLine other)
    {
        (double alongMin, double alongMax, double perp) = other.ProjectInto(line);
        double tolerance = UnitManager.MmToFoot(DimensionThresholds.CornerJoinMm);
        if (alongMax <= line.AlongMin + tolerance || alongMin >= line.AlongMax - tolerance)
        {
            return false;
        }

        return !SegmentMergePredicate.AreParallel(line.Direction, other.Direction)
            || Math.Abs(perp - line.PerpOffset) > UnitManager.MmToFoot(SameAxisPerpMm);
    }

    private static bool IsNear(LabelPoint point, LabelPoint start, LabelPoint end, double pad)
        => point.X >= Math.Min(start.X, end.X) - pad && point.X <= Math.Max(start.X, end.X) + pad
            && point.Y >= Math.Min(start.Y, end.Y) - pad && point.Y <= Math.Max(start.Y, end.Y) + pad;

    private static LabelPoint[] BuildTextCenters(DimLine line)
    {
        IReadOnlyList<double> references = line.ReferenceAlongFt;
        if (references.Count >= 2)
        {
            var centers = new LabelPoint[references.Count - 1];
            for (int i = 1; i < references.Count; i++)
            {
                centers[i - 1] = PointAt(line, (references[i - 1] + references[i]) / 2);
            }

            return centers;
        }

        return [PointAt(line, (line.AlongMin + line.AlongMax) / 2)];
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
