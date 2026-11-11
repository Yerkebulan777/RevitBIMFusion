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

    // Text grows toward the shift normal, so only that side crowds it; a line without a shift averages both sides, like Gap.
    internal readonly record struct PreparedLine(DimLine Line, LabelPoint[] Probes, int[] Sides, double[]?[][] WallFactorsBySide);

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
        LabelPoint[] probes = BuildProbes(line);
        int[] sides = line.NoShift ? [1, -1] : [1];
        return new(line, probes, sides, BuildWallFactors(line, probes, walls, sides));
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
        var candidates = new List<(LabelPoint Start, LabelPoint End)>();
        for (int i = 0; i < lines.Count; i++)
        {
            DimLine other = lines[i];
            if (other.TraceId != line.TraceId && IsObstacle(line, other))
            {
                candidates.Add((PointAt(other, other.AlongMin), PointAt(other, other.AlongMax)));
            }
        }

        double sum = 0;
        var obstacles = new List<(LabelPoint Start, LabelPoint End)>(candidates.Count);
        for (int s = 0; s < prepared.Sides.Length; s++)
        {
            obstacles.Clear();
            foreach ((LabelPoint start, LabelPoint end) in candidates)
            {
                LabelPoint clippedStart = start, clippedEnd = end;
                if (TryClipToSide(line, prepared.Sides[s], ref clippedStart, ref clippedEnd))
                {
                    obstacles.Add((clippedStart, clippedEnd));
                }
            }

            sum += MeasureSide(prepared.Probes, obstacles, prepared.WallFactorsBySide[s]);
        }

        return sum / prepared.Sides.Length;
    }

    private static double MeasureSide(LabelPoint[] probes, List<(LabelPoint Start, LabelPoint End)> obstacles, double[]?[] sideWallFactors)
    {
        double reach = ReachFt;
        double sum = 0;
        for (int c = 0; c < probes.Length; c++)
        {
            LabelPoint probe = probes[c];
            double open = 1;
            for (int i = 0; i < obstacles.Count; i++)
            {
                (LabelPoint start, LabelPoint end) = obstacles[i];
                if (IsNear(probe, start, end, reach))
                {
                    open *= 1 - Weight(Distance(probe, start, end));
                }
            }

            double[]? wallFactors = sideWallFactors[c];
            if (wallFactors is not null)
            {
                for (int i = 0; i < wallFactors.Length; i++)
                {
                    open *= wallFactors[i];
                }
            }

            sum += (2 * Math.Max(0, open)) - 1;
        }

        return sum / probes.Length;
    }

    private static double[]?[][] BuildWallFactors(DimLine line, LabelPoint[] probes, IReadOnlyList<PlanWallAxes.Axis> walls, int[] sides)
    {
        double[]?[][] factors = [.. sides.Select(_ => new double[]?[probes.Length])];
        if (walls.Count == 0 || probes.Length == 0)
        {
            return factors;
        }

        double reach = ReachFt;
        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        for (int i = 0; i < probes.Length; i++)
        {
            LabelPoint probe = probes[i];
            minX = Math.Min(minX, probe.X);
            maxX = Math.Max(maxX, probe.X);
            minY = Math.Min(minY, probe.Y);
            maxY = Math.Max(maxY, probe.Y);
        }

        minX -= reach;
        maxX += reach;
        minY -= reach;
        maxY += reach;
        HashSet<long>? own = null;
        List<(LabelPoint Start, LabelPoint End, long HostId)>? nearbyWalls = null;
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
            if (own.Contains(wall.HostId) && !IsOwnCrossObstacle(line, wall, start, end))
            {
                continue;
            }

            // Host 0 is an anonymous axis: it gets a key of its own and never merges with another.
            nearbyWalls ??= [];
            nearbyWalls.Add((start, end, wall.HostId == 0 ? ~(long)i : wall.HostId));
        }

        if (nearbyWalls is null)
        {
            return factors;
        }

        var sideWalls = new List<(LabelPoint Start, LabelPoint End, long Key)>(nearbyWalls.Count);
        var nearestByKey = new Dictionary<long, double>();
        for (int s = 0; s < sides.Length; s++)
        {
            sideWalls.Clear();
            foreach ((LabelPoint start, LabelPoint end, long key) in nearbyWalls)
            {
                LabelPoint clippedStart = start, clippedEnd = end;
                if (TryClipToSide(line, sides[s], ref clippedStart, ref clippedEnd))
                {
                    sideWalls.Add((clippedStart, clippedEnd, key));
                }
            }

            for (int c = 0; c < probes.Length; c++)
            {
                LabelPoint probe = probes[c];
                nearestByKey.Clear();
                foreach ((LabelPoint start, LabelPoint end, long key) in sideWalls)
                {
                    if (IsNear(probe, start, end, reach))
                    {
                        // One element is one obstacle: the four faces of a column count once, by the nearest.
                        double distance = Distance(probe, start, end);
                        nearestByKey[key] = nearestByKey.TryGetValue(key, out double known) ? Math.Min(known, distance) : distance;
                    }
                }

                factors[s][c] = nearestByKey.Count == 0 ? null : [.. nearestByKey.Values.Select(static distance => 1 - Weight(distance))];
            }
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

    // An own parallel wall or column face is the line's host; an own cross wall crowds like a crossing line unless it only meets the line's end.
    private static bool IsOwnCrossObstacle(DimLine line, PlanWallAxes.Axis wall, LabelPoint start, LabelPoint end)
    {
        if (VectorHelper.IsParallel(line.Direction, wall.Direction))
        {
            return false;
        }

        double along0 = (start.X * line.Direction.X) + (start.Y * line.Direction.Y);
        double along1 = (end.X * line.Direction.X) + (end.Y * line.Direction.Y);
        double tolerance = UnitManager.MmToFoot(DimensionThresholds.CornerJoinMm);
        return Math.Max(along0, along1) > line.AlongMin + tolerance && Math.Min(along0, along1) < line.AlongMax - tolerance;
    }

    // Keeps the part of an obstacle on the given side of the line (+1 along the shift normal, −1 against it).
    private static bool TryClipToSide(DimLine line, int side, ref LabelPoint start, ref LabelPoint end)
    {
        double v0 = side * ((start.X * line.ShiftNormal.X) + (start.Y * line.ShiftNormal.Y) - line.PerpOffset);
        double v1 = side * ((end.X * line.ShiftNormal.X) + (end.Y * line.ShiftNormal.Y) - line.PerpOffset);
        if (Math.Max(v0, v1) <= 1e-9)
        {
            return false;
        }

        if (v0 < 0)
        {
            start += (end - start) * (v0 / (v0 - v1));
        }
        else if (v1 < 0)
        {
            end += (start - end) * (v1 / (v1 - v0));
        }

        return true;
    }

    private static bool IsNear(LabelPoint point, LabelPoint start, LabelPoint end, double pad)
        => point.X >= Math.Min(start.X, end.X) - pad && point.X <= Math.Max(start.X, end.X) + pad
            && point.Y >= Math.Min(start.Y, end.Y) - pad && point.Y <= Math.Max(start.Y, end.Y) + pad;

    // The same probes as the mean depth: the middle of each equal piece of about AlongProbeStepMm.
    private static LabelPoint[] BuildProbes(DimLine line)
    {
        int count = DimensionThresholds.CalculateProbePieceCount(
            line.AlongMax - line.AlongMin,
            UnitManager.MmToFoot(DimensionThresholds.AlongProbeStepMm),
            DimensionThresholds.MinAlongDepthProbeCount);
        var probes = new LabelPoint[count];
        for (int i = 0; i < count; i++)
        {
            probes[i] = PointAt(line, MeanDepthProfile.ProbeAlong(line.AlongMin, line.AlongMax, count, i));
        }

        return probes;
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
