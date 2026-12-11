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
    private const double SufficientTextGapMm = 1500;

    // Area scale of the two-rectangle intersection: at or below the first area the score is −1, at or above the second +1.
    private const double MinSquareAreaM2 = 0.5;
    private const double MaxSquareAreaM2 = 5;

    // Width of the central depth rectangle.
    private const double CentralStripWidthMm = 1000;

    // The depth rectangles stop here when nothing is in front: 1 m wide times this depth already reaches the top of the area scale.
    internal const double MaxDepthMm = 5000;

    // An outline must overlap the strip by at least this much to bound it: walls that only meet the line end do not.

    // A same-direction parallel line this close to the axis is a merge or duplicate partner, not an obstacle for the text.
    private const double SameAxisPerpMm = 300;

    // Text grows toward the shift normal, so only that side crowds it.
    // MeanOwnAxisFt is the mean own parallel wall axis the depth rectangles grow from; null when the line has none, and then the square is skipped.
    // SquareObstacles are framed and sorted against that axis once here and reused by every Measure pass: walls never change between them.
    internal readonly record struct OutlinePolygon((double X, double Y)[] Corners, bool IsAxis);

    internal readonly record struct PreparedLine(
        DimLine Line,
        IReadOnlyList<PlanWallAxes.Axis> GapObstacles,
        LabelPoint[] Probes,
        double[]?[] WallFactors,
        double? MeanOwnAxisFt,
        SquareObstacle[] SquareObstacles,
        OutlinePolygon[] Outlines);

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

    // Neighbours and walls are framed this far around a line: the depth rectangles reach MaxDepthMm, the probes ReachFt.
    internal static double ObstaclePadFt(double lineLengthFt) => Math.Max(ReachFt, Math.Max(lineLengthFt, UnitManager.MmToFoot(MaxDepthMm)));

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

        PlanWallAxes.Axis[] gapLines = [.. lines
            .Where(other => other.TraceId != line.TraceId
                && SegmentMergePredicate.AreParallel(line.Direction, other.Direction)
                && IsObstacle(line, other))
            .Select(PlanWallAxes.ToAxis)];
        int gapMm = gapLines.Length == 0
            ? line.ScoreGapMm
            : PlanWallAxes.MeasureScoreGapMm(line.Span, prepared.GapObstacles, gapLines);
        double gap = DimLineScore.GapShare(gapMm);
        double crowding = Measure(prepared, lines);
        int crossings = CountCrossings(line, lines);
        return Math.Abs(gap - score.Gap) < 1e-9 && Math.Abs(crowding - score.Crowding) < 1e-9 && crossings == score.LineCrossings
            ? line
            : line with { Score = score with { Gap = gap, Crowding = crowding, LineCrossings = crossings } };
    }

    internal static PreparedLine Prepare(DimLine line, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        LabelPoint[] probes = BuildProbes(line);
        double? ownAxis = MeanOwnParallelAxisFt(line, walls);
        return new(
            line,
            walls,
            probes,
            BuildWallFactors(line, probes, walls),
            ownAxis,
            ownAxis is null ? [] : BuildSquareObstacles(line, walls, ownAxis.Value),
            ownAxis is null ? [] : BuildOutlineObstacles(line, walls, ownAxis.Value));
    }

    // Visible wall and column outlines in the line frame (x along the line, y depth from the own axis toward the shift); empty without outlines.
    // The line's own hosts are skipped: the wall the dimension measures never bounds its own free depth.
    private static OutlinePolygon[] BuildOutlineObstacles(DimLine line, IReadOnlyList<PlanWallAxes.Axis> walls, double ownAxis)
    {
        if (walls is not OutlineObstacleSet set)
        {
            return [];
        }

        HashSet<long> own = line.BoundaryRawIds;
        double maxDepth = UnitManager.MmToFoot(MaxDepthMm);
        var polygons = new List<OutlinePolygon>();
        foreach ((long hostId, LabelQuad quad) in set.Outlines(line.Direction))
        {
            if (own.Contains(hostId))
            {
                continue;
            }

            LabelPoint[] quadCorners = quad.Corners();
            var corners = new (double X, double Y)[4];
            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
            for (int c = 0; c < 4; c++)
            {
                double x = (quadCorners[c].X * line.Direction.X) + (quadCorners[c].Y * line.Direction.Y);
                double y = (quadCorners[c].X * line.ShiftNormal.X) + (quadCorners[c].Y * line.ShiftNormal.Y) - ownAxis;
                corners[c] = (x, y);
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
            }

            if (maxX > line.AlongMin && minX < line.AlongMax && maxY >= 0 && minY < maxDepth)
            {
                polygons.Add(new(corners, quad.HalfHeight <= PlanWallAxes.ParallelEpsilon));
            }
        }

        return [.. polygons];
    }

    internal static DimLine OrientForText(
        DimLine line, IReadOnlyList<DimLine> neighbours, IReadOnlyList<PlanWallAxes.Axis> obstacles, bool stopAtSufficientGap)
    {
        double forwardGap = PlanWallAxes.MeasureTextGapMm(line.Span, obstacles);
        if (stopAtSufficientGap && forwardGap >= SufficientTextGapMm - 1e-9)
        {
            return line;
        }

        DimLine reverse = ReverseNormal(line);
        double forwardSpace = MeasureTextSide(line, neighbours, obstacles, forwardGap);
        double reverseSpace = MeasureTextSide(reverse, neighbours, obstacles);
        return reverseSpace - forwardSpace > 1e-9 ? reverse : line;
    }

    internal static DimLine ReverseNormal(DimLine line) => line with
    {
        ShiftNormal = line.ShiftNormal.Negate(),
        PerpOffset = -line.PerpOffset,
        WallAxes = line.WallAxes?.Select(static axis => -axis).ToArray(),
    };

    internal static double MeasureTextSide(
        DimLine line, IReadOnlyList<DimLine> neighbours, IReadOnlyList<PlanWallAxes.Axis> obstacles, double? gap = null)
        => ((gap ?? PlanWallAxes.MeasureTextGapMm(line.Span, obstacles)) + MeasureRectangleDepthMm(line, neighbours, obstacles)) / 2;

    /// <summary>
    /// The two-rectangle intersection area expressed as a length: area divided by the 1 m central strip, capped at MaxDepthMm.
    /// It is the depth of a 1 m wide free rectangle of the same area, so it compares directly with a wall gap in mm.
    /// The own axis is the mean own parallel wall axis, or the line itself when it has none.
    /// </summary>
    internal static double MeasureRectangleDepthMm(DimLine line, IReadOnlyList<DimLine> lines, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        double ownAxis = MeanOwnParallelAxisFt(line, walls) ?? line.PerpOffset;
        var candidates = new List<(LabelPoint Start, LabelPoint End)>();
        for (int i = 0; i < lines.Count; i++)
        {
            DimLine other = lines[i];
            if (!ReferenceEquals(other, line) && (line.TraceId <= 0 || other.TraceId != line.TraceId) && IsObstacle(line, other))
            {
                candidates.Add((PointAt(other, other.AlongMin), PointAt(other, other.AlongMax)));
            }
        }

        PreparedLine prepared = new(line, walls, [], [], ownAxis, BuildSquareObstacles(line, walls, ownAxis), BuildOutlineObstacles(line, walls, ownAxis));
        double areaM2 = UnitManager.FootSqToMeterSq(MeasureIntersectionAreaFt(prepared, candidates, ownAxis));
        return Math.Min(MaxDepthMm, areaM2 * 1000 / (CentralStripWidthMm / 1000));
    }

    /// <summary>
    /// The Outline every Collision count uses: the line length (less the corner tolerance at both ends) by height H, from the line toward the shift normal.
    /// With H = 0 it is the line segment itself.
    /// </summary>
    internal static LabelQuad Outline(LabelPoint start, LabelPoint end, LabelPoint shiftNormal, double height)
    {
        LabelPoint span = end - start;
        double length = span.Length;
        LabelPoint axis = length < 1e-12 ? new LabelPoint(1, 0) : span * (1 / length);
        LabelPoint normal = shiftNormal * (1 / Math.Max(shiftNormal.Length, 1e-12));
        double tolerance = UnitManager.MmToFoot(DimensionThresholds.CornerJoinMm);
        LabelPoint center = ((start + end) * 0.5) + (normal * (height / 2));
        return new LabelQuad(center, axis, Math.Max(0, (length / 2) - tolerance), height / 2);
    }

    /// <summary>
    /// The one Collision count: targets (wall and column footprints, foreign texts, other lines' outlines) that overlap <paramref name="outline"/>.
    /// <paramref name="owner"/> maps a target to the key it counts under (several targets of one host count once), or null to skip it; by default each target counts itself.
    /// </summary>
    internal static int CountOutlineHits(LabelQuad outline, IReadOnlyList<LabelQuad> targets, PlanXyIndex? index = null, Func<int, long?>? owner = null)
    {
        var keys = new HashSet<long>();
        void Check(int i)
        {
            if (outline.Intersects(targets[i]) && (owner is null ? i : owner(i)) is long key)
            {
                keys.Add(key);
            }
        }

        if (index is null)
        {
            for (int i = 0; i < targets.Count; i++)
            {
                Check(i);
            }
        }
        else
        {
            index.Visit(outline.Bounds, Check);
        }

        return keys.Count;
    }

    // Other dimension lines count by their own outline; lines sharing an end (a corner) do not collide.
    internal static int CountCrossings(DimLine line, IReadOnlyList<DimLine> lines)
    {
        LabelPoint start = PointAt(line, line.AlongMin);
        LabelPoint end = PointAt(line, line.AlongMax);
        double tolerance = UnitManager.MmToFoot(DimensionThresholds.CornerJoinMm);
        var targets = new LabelQuad[lines.Count];
        var counted = new bool[lines.Count];
        for (int i = 0; i < lines.Count; i++)
        {
            DimLine other = lines[i];
            LabelPoint otherStart = PointAt(other, other.AlongMin);
            LabelPoint otherEnd = PointAt(other, other.AlongMax);
            targets[i] = LineOutline(other, otherStart, otherEnd);
            counted[i] = other.TraceId != line.TraceId
                && (otherStart - start).Length > tolerance && (otherStart - end).Length > tolerance
                && (otherEnd - start).Length > tolerance && (otherEnd - end).Length > tolerance;
        }

        return CountOutlineHits(LineOutline(line, start, end), targets, owner: i => counted[i] ? i : null);
    }

    private static LabelQuad LineOutline(DimLine line, LabelPoint start, LabelPoint end)
        => Outline(start, end, new LabelPoint(line.ShiftNormal.X, line.ShiftNormal.Y), line.Score?.OutlineHeightFt ?? 0);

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
        var obstacles = new List<(LabelPoint Start, LabelPoint End)>(candidates.Count);
        foreach ((LabelPoint start, LabelPoint end) in candidates)
        {
            LabelPoint clippedStart = start, clippedEnd = end;
            if (TryClipToSide(line, ref clippedStart, ref clippedEnd))
            {
                obstacles.Add((clippedStart, clippedEnd));
            }
        }

        return MeasureSide(prepared.Probes, obstacles, prepared.WallFactors);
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
        if (walls is OutlineObstacleSet)
        {
            return [];
        }

        HashSet<long> own = line.BoundaryRawIds;
        var obstacles = new List<SquareObstacle>();
        double pad = ObstaclePadFt(line.Length);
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

    // Two depth rectangles from the own axis toward the shift, each ending at the first obstacle outline: a 1 m wide one centred on the line and one as wide as the line.
    // The score comes from the area of their intersection.
    private static double MeasureSquare(PreparedLine prepared, List<(LabelPoint Start, LabelPoint End)> candidates, double ownAxis)
        => SquareScore(MeasureIntersectionAreaFt(prepared, candidates, ownAxis));

    private static double MeasureIntersectionAreaFt(
        PreparedLine prepared,
        List<(LabelPoint Start, LabelPoint End)> candidates,
        double ownAxis)
    {
        DimLine line = prepared.Line;
        var obstacles = new List<SquareObstacle>(prepared.SquareObstacles.Length + candidates.Count);
        obstacles.AddRange(prepared.SquareObstacles);
        for (int i = 0; i < candidates.Count; i++)
        {
            obstacles.Add(ToSquareFrame(line, candidates[i].Start, candidates[i].End, ownAxis, 0));
        }

        double maxDepth = UnitManager.MmToFoot(MaxDepthMm);
        double centre = (line.AlongMin + line.AlongMax) / 2;
        double half = UnitManager.MmToFoot(CentralStripWidthMm) / 2;
        double stripLow = Math.Max(line.AlongMin, centre - half);
        double stripHigh = Math.Min(line.AlongMax, centre + half);
        double centralDepth = MeasureDepth(obstacles, prepared.Outlines, stripLow, stripHigh, maxDepth);
        double fullDepth = MeasureDepth(obstacles, prepared.Outlines, line.AlongMin, line.AlongMax, maxDepth);

        // Both rectangles start on the own axis and the central strip lies inside the line span, so the intersection is the strip times the shallower depth.
        return (stripHigh - stripLow) * Math.Min(centralDepth, fullDepth);
    }

    // Depth of the free rectangle over [low, high]: the nearest obstacle outline (segment dilated by its half-width) in front of the own axis, capped by maxDepth.
    private static double MeasureDepth(List<SquareObstacle> obstacles, OutlinePolygon[] outlines, double low, double high, double maxDepth)
    {
        double depth = maxDepth;
        foreach (OutlinePolygon polygon in outlines)
        {
            depth = Math.Min(depth, PolygonDepth(polygon, low, high));
        }

        for (int i = 0; i < obstacles.Count; i++)
        {
            SquareObstacle obstacle = obstacles[i];
            double from = low - obstacle.HalfWidth;
            double to = high + obstacle.HalfWidth;
            double spanX = obstacle.X1 - obstacle.X0;
            double t0 = 0, t1 = 1;
            if (Math.Abs(spanX) > 1e-12)
            {
                double a = (from - obstacle.X0) / spanX;
                double b = (to - obstacle.X0) / spanX;
                t0 = Math.Max(0, Math.Min(a, b));
                t1 = Math.Min(1, Math.Max(a, b));
            }
            else if (obstacle.X0 < from || obstacle.X0 > to)
            {
                continue;
            }

            if (t0 > t1)
            {
                continue;
            }

            double yA = obstacle.Y0 + ((obstacle.Y1 - obstacle.Y0) * t0);
            double yB = obstacle.Y0 + ((obstacle.Y1 - obstacle.Y0) * t1);
            if (Math.Max(yA, yB) + obstacle.HalfWidth < 0)
            {
                continue;
            }

            depth = Math.Min(depth, Math.Max(0, Math.Min(yA, yB) - obstacle.HalfWidth));
        }

        return depth;
    }

    // Depth of a convex outline over the strip [low, high]: its lowest point inside the strip; behind the own axis or barely touching the strip it does not bound the depth.
    private static double PolygonDepth(OutlinePolygon polygon, double low, double high)
    {
        List<(double X, double Y)> clipped = ClipX(ClipX([.. polygon.Corners], low, keepGreater: true), high, keepGreater: false);
        if (clipped.Count == 0)
        {
            return double.PositiveInfinity;
        }

        double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
        foreach ((double x, double y) in clipped)
        {
            minX = Math.Min(minX, x);
            maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y);
            maxY = Math.Max(maxY, y);
        }

        // A zero-width wall axis can cross the rectangle even when it has no along projection.
        bool openingAxisInside = polygon.IsAxis
            && minX > low + PlanWallAxes.ParallelEpsilon && maxX < high - PlanWallAxes.ParallelEpsilon;
        if ((!openingAxisInside && maxX - minX < UnitManager.MmToFoot(PlanWallAxes.OutlineOverlapMinMm)) || maxY < 0)
        {
            return double.PositiveInfinity;
        }

        return Math.Max(0, minY);
    }

    // One Sutherland-Hodgman pass against the vertical line x = limit.
    private static List<(double X, double Y)> ClipX(List<(double X, double Y)> polygon, double limit, bool keepGreater)
    {
        var result = new List<(double X, double Y)>(polygon.Count + 2);
        for (int i = 0; i < polygon.Count; i++)
        {
            (double X, double Y) current = polygon[i];
            (double X, double Y) previous = polygon[(i + polygon.Count - 1) % polygon.Count];
            bool currentIn = keepGreater ? current.X >= limit : current.X <= limit;
            bool previousIn = keepGreater ? previous.X >= limit : previous.X <= limit;
            if (currentIn != previousIn)
            {
                double t = (limit - previous.X) / (current.X - previous.X);
                result.Add((limit, previous.Y + ((current.Y - previous.Y) * t)));
            }

            if (currentIn)
            {
                result.Add(current);
            }
        }

        return result;
    }

    // Line frame of a square obstacle: x along the line, y depth from the own axis toward the shift.
    private static SquareObstacle ToSquareFrame(DimLine line, LabelPoint start, LabelPoint end, double ownAxis, double halfWidth)
        => new(
            (start.X * line.Direction.X) + (start.Y * line.Direction.Y),
            (start.X * line.ShiftNormal.X) + (start.Y * line.ShiftNormal.Y) - ownAxis,
            (end.X * line.Direction.X) + (end.Y * line.Direction.Y),
            (end.X * line.ShiftNormal.X) + (end.Y * line.ShiftNormal.Y) - ownAxis,
            halfWidth);

    private static double SquareScore(double areaFtSq)
    {
        double areaM2 = UnitManager.FootSqToMeterSq(areaFtSq);
        return (2 * DimLineScore.NormalizeRange(areaM2, MinSquareAreaM2, MaxSquareAreaM2)) - 1;
    }

    private static double MeasureSide(LabelPoint[] probes, List<(LabelPoint Start, LabelPoint End)> obstacles, double[]?[] wallFactors)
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

            double[]? probeFactors = wallFactors[c];
            if (probeFactors is not null)
            {
                for (int i = 0; i < probeFactors.Length; i++)
                {
                    open *= probeFactors[i];
                }
            }

            sum += (2 * Math.Max(0, open)) - 1;
        }

        return sum / probes.Length;
    }

    private static double[]?[] BuildWallFactors(DimLine line, LabelPoint[] probes, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        var factors = new double[]?[probes.Length];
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
        foreach ((LabelPoint start, LabelPoint end, long key) in nearbyWalls)
        {
            LabelPoint clippedStart = start, clippedEnd = end;
            if (TryClipToSide(line, ref clippedStart, ref clippedEnd))
            {
                sideWalls.Add((clippedStart, clippedEnd, key));
            }
        }

        var nearestByKey = new Dictionary<long, double>();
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

            factors[c] = nearestByKey.Count == 0 ? null : [.. nearestByKey.Values.Select(static distance => 1 - Weight(distance))];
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
            || other.HasOpposingShift(line)
            || Math.Abs(perp - line.PerpOffset) >= UnitManager.MmToFoot(SameAxisPerpMm - 0.5);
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

    // Keeps the part of an obstacle on the shift-normal side of the line, where the text grows.
    private static bool TryClipToSide(DimLine line, ref LabelPoint start, ref LabelPoint end)
    {
        double v0 = (start.X * line.ShiftNormal.X) + (start.Y * line.ShiftNormal.Y) - line.PerpOffset;
        double v1 = (end.X * line.ShiftNormal.X) + (end.Y * line.ShiftNormal.Y) - line.PerpOffset;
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
