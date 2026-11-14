using Autodesk.Revit.DB;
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

    // Inscribed-square area scale: at or below the first area the square scores −1, at or above the second +1.
    private const double MinSquareAreaM2 = 0.5;
    private const double MaxSquareAreaM2 = 3;

    // The square side is a multiple of this step; the largest fitting multiple is found by binary search.
    private const double SquareSideStepMm = 50;

    // A parallel line this close to the axis is a merge or duplicate partner, not an obstacle for the text.
    private const double SameAxisPerpMm = 150;

    // Text grows toward the shift normal, so only that side crowds it; a line without a shift averages both sides, like Gap.
    // MeanOwnAxisFt is the mean own parallel wall axis the inscribed square grows from; null when the line has none, and then the square is skipped.
    // SquareObstacles are framed and sorted against that axis once here and reused by every Measure pass: walls never change between them.
    internal readonly record struct PreparedLine(
        DimLine Line,
        LabelPoint[] Probes,
        int[] Sides,
        double[]?[][] WallFactorsBySide,
        double? MeanOwnAxisFt,
        SquareObstacle[] SquareObstacles);

    // A square obstacle in the line frame: a segment with the element half-width and its projections, prepared once.
    // LeftExtent (XMin − HalfWidth) doubles as the sort key: ordered by it, the fitting scan stops once the window is behind every rest.
    internal readonly record struct SquareObstacle(
        double X0, double Y0, double X1, double Y1, double HalfWidth, double XMin, double XMax, double YMin, double YMax, double LeftExtent)
    {
        public SquareObstacle(double x0, double y0, double x1, double y1, double halfWidth)
            : this(
                x0, y0, x1, y1, halfWidth,
                Math.Min(x0, x1), Math.Max(x0, x1), Math.Min(y0, y1), Math.Max(y0, y1),
                Math.Min(x0, x1) - halfWidth)
        {
        }
    }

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
        int[] sides = [1];
        double? ownAxis = MeanOwnParallelAxisFt(line, walls);
        return new(
            line,
            probes,
            sides,
            BuildWallFactors(line, probes, walls, sides),
            ownAxis,
            ownAxis is null ? [] : BuildSquareObstacles(line, walls, ownAxis.Value));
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

        double crowding = MeasureProbes(prepared, candidates);

        // The square adds the free space from the mean own-wall axis; without own parallel walls the probe score stands alone.
        return prepared.MeanOwnAxisFt is not double ownAxis ? crowding : (crowding + MeasureSquare(prepared, candidates, ownAxis)) / 2;
    }

    private static double MeasureProbes(PreparedLine prepared, List<(LabelPoint Start, LabelPoint End)> candidates)
    {
        DimLine line = prepared.Line;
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

    // The mean axis of the own parallel walls: the average of their signed offsets along the shift normal.
    private static double? MeanOwnParallelAxisFt(DimLine line, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        HashSet<long> own = line.BoundaryRawIds;
        double sum = 0;
        int count = 0;
        for (int i = 0; i < walls.Count; i++)
        {
            PlanWallAxes.Axis wall = walls[i];
            if (!own.Contains(wall.HostId) || !VectorHelper.IsParallel(line.Direction, wall.Direction))
            {
                continue;
            }

            XYZ middle = wall.Start + (wall.Direction * (wall.Length / 2));
            sum += middle.DotProduct(line.ShiftNormal);
            count++;
        }

        return count == 0 ? null : sum / count;
    }

    // Square obstacles are the crowding wall candidates framed against the own axis; nothing is built in the model.
    private static SquareObstacle[] BuildSquareObstacles(DimLine line, IReadOnlyList<PlanWallAxes.Axis> walls, double ownAxis)
    {
        HashSet<long> own = line.BoundaryRawIds;
        var obstacles = new List<SquareObstacle>();
        double pad = Math.Max(ReachFt, line.Length);
        for (int i = 0; i < walls.Count; i++)
        {
            PlanWallAxes.Axis wall = walls[i];
            var start = new LabelPoint(wall.Start.X, wall.Start.Y);
            var end = new LabelPoint(start.X + (wall.Direction.X * wall.Length), start.Y + (wall.Direction.Y * wall.Length));
            SquareObstacle framed = ToSquareFrame(line, start, end, ownAxis, wall.HalfWidth);
            double reach = pad + wall.HalfWidth;
            if (framed.XMax < line.AlongMin - reach || framed.XMin > line.AlongMax + reach
                || framed.YMax < -wall.HalfWidth || framed.YMin > reach)
            {
                continue;
            }

            if (own.Contains(wall.HostId) && !IsOwnCrossObstacle(line, wall, start, end))
            {
                continue;
            }

            obstacles.Add(framed);
        }

        SquareObstacle[] array = [.. obstacles];
        Array.Sort(array, static (left, right) => left.LeftExtent < right.LeftExtent ? -1 : left.LeftExtent > right.LeftExtent ? 1 : 0);
        return array;
    }

    // The inscribed-square score: per probe the largest square from the own axis toward the shift that misses every obstacle.
    private static double MeasureSquare(
        PreparedLine prepared,
        List<(LabelPoint Start, LabelPoint End)> candidates,
        double ownAxis)
    {
        DimLine line = prepared.Line;
        var combined = new List<SquareObstacle>(prepared.SquareObstacles.Length + candidates.Count);
        combined.AddRange(prepared.SquareObstacles);
        for (int i = 0; i < candidates.Count; i++)
        {
            // A neighbour fully behind the own axis never reaches the depth band, and one deeper than the line length
            // never reaches a side that fits the span — the side is capped by the span.
            SquareObstacle framed = ToSquareFrame(line, candidates[i].Start, candidates[i].End, ownAxis, 0);
            if (framed.YMax >= 0 && framed.YMin <= line.Length)
            {
                combined.Add(framed);
            }
        }

        // The sort key lets the fitting scan break out of the tail; sorting once here serves every probe and side.
        SquareObstacle[] obstacles = [.. combined];
        Array.Sort(obstacles, static (left, right) => left.LeftExtent < right.LeftExtent ? -1 : left.LeftExtent > right.LeftExtent ? 1 : 0);
        double step = UnitManager.MmToFoot(SquareSideStepMm);
        var blocked = new List<(double Low, double High)>(obstacles.Length);
        double sum = 0;
        for (int c = 0; c < prepared.Probes.Length; c++)
        {
            LabelPoint probe = prepared.Probes[c];
            double along = (probe.X * line.Direction.X) + (probe.Y * line.Direction.Y);
            sum += SquareScore(LargestSquareSide(line, along, obstacles, step, blocked));
        }

        return sum / prepared.Probes.Length;
    }

    // Line frame of a square obstacle: x along the line, y depth from the own axis toward the shift.
    private static SquareObstacle ToSquareFrame(DimLine line, LabelPoint start, LabelPoint end, double ownAxis, double halfWidth)
        => new(
            (start.X * line.Direction.X) + (start.Y * line.Direction.Y),
            (start.X * line.ShiftNormal.X) + (start.Y * line.ShiftNormal.Y) - ownAxis,
            (end.X * line.Direction.X) + (end.Y * line.Direction.Y),
            (end.X * line.ShiftNormal.X) + (end.Y * line.ShiftNormal.Y) - ownAxis,
            halfWidth);

    // The largest grid-multiple side whose square fits: the base lies on the own axis, covers the probe and stays inside the line span.
    // Fitting is monotone — where a bigger square fits, any smaller one does too — so the multiple is found by binary search.
    private static double LargestSquareSide(
        DimLine line,
        double probe,
        SquareObstacle[] obstacles,
        double step,
        List<(double Low, double High)> blocked)
    {
        if (line.Length < step)
        {
            return SquareFits(line, probe, line.Length, obstacles, blocked) ? line.Length : 0;
        }

        int best = 0;
        int low = 1;
        int high = (int)((line.Length / step) + 1e-9);
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (SquareFits(line, probe, middle * step, obstacles, blocked))
            {
                best = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return best * step;
    }

    // The square fits when some base position covers the probe, stays inside the line span and slips between the blocked ranges.
    private static bool SquareFits(
        DimLine line,
        double probe,
        double side,
        SquareObstacle[] obstacles,
        List<(double Low, double High)> blocked)
    {
        double low = Math.Max(line.AlongMin, probe - side);
        double high = Math.Min(line.AlongMax - side, probe);
        if (low > high + 1e-9)
        {
            return false;
        }

        blocked.Clear();
        for (int i = 0; i < obstacles.Length; i++)
        {
            ref SquareObstacle obstacle = ref obstacles[i];

            // Sorted by LeftExtent: from here on every blocked range starts beyond the window for this side.
            if (obstacle.LeftExtent - side > high)
            {
                break;
            }

            // Cheap rejects: too deep for this side, behind the base plane, or left of the window at any base position.
            if (obstacle.YMin > side + obstacle.HalfWidth || obstacle.YMax < -obstacle.HalfWidth
                || obstacle.XMax + obstacle.HalfWidth < low)
            {
                continue;
            }

            // The whole segment inside the band is the common case: parallel walls and neighbour lines.
            double lo, hi;
            if (obstacle.YMin >= -obstacle.HalfWidth && obstacle.YMax <= side + obstacle.HalfWidth)
            {
                lo = obstacle.XMin;
                hi = obstacle.XMax;
            }
            else if (BandXRange(in obstacle, side) is { } range)
            {
                lo = range.Low;
                hi = range.High;
            }
            else
            {
                continue;
            }

            // Blocked base positions: the in-band x-range dilated by the half-width — square dilation, exact for
            // parallel and perpendicular walls, slightly cautious for angled ones.
            blocked.Add((lo - obstacle.HalfWidth - side, hi + obstacle.HalfWidth));
        }

        // A single base position only needs to fall outside every blocked range; a range needs a gap between them.
        if (high - low <= 1e-9)
        {
            double point = (low + high) / 2;
            for (int i = 0; i < blocked.Count; i++)
            {
                if (blocked[i].Low <= point && point <= blocked[i].High)
                {
                    return false;
                }
            }

            return true;
        }

        blocked.Sort(static (left, right) => left.Low < right.Low ? -1 : left.Low > right.Low ? 1 : 0);
        double covered = low;
        for (int i = 0; i < blocked.Count; i++)
        {
            if (blocked[i].Low > covered)
            {
                return true;
            }

            if (blocked[i].High > covered)
            {
                covered = blocked[i].High;
            }

            if (covered >= high)
            {
                return false;
            }
        }

        return covered < high;
    }

    // X-range of the segment part inside the depth band; null when the band misses the segment. Only angled straddlers get here.
    private static (double Low, double High)? BandXRange(in SquareObstacle obstacle, double side)
    {
        double bandLow = -obstacle.HalfWidth;
        double bandHigh = side + obstacle.HalfWidth;
        double min = 0, max = 1;
        double depth = obstacle.Y1 - obstacle.Y0;
        if (Math.Abs(depth) > 1e-12)
        {
            double at0 = (bandLow - obstacle.Y0) / depth;
            double at1 = (bandHigh - obstacle.Y0) / depth;
            min = Math.Max(min, Math.Min(at0, at1));
            max = Math.Min(max, Math.Max(at0, at1));
        }
        else if (obstacle.Y0 < bandLow || obstacle.Y0 > bandHigh)
        {
            return null;
        }

        if (min > max)
        {
            return null;
        }

        double along = obstacle.X1 - obstacle.X0;
        double lo = obstacle.X0 + (min * along);
        double hi = obstacle.X0 + (max * along);
        return (Math.Min(lo, hi), Math.Max(lo, hi));
    }

    private static double SquareScore(double sideFt)
    {
        double areaM2 = UnitManager.FootSqToMeterSq(sideFt * sideFt);
        return (2 * DimLineScore.NormalizeRange(areaM2, MinSquareAreaM2, MaxSquareAreaM2)) - 1;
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
