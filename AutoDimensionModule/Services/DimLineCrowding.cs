using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class DimLineCrowding
{
    private const double SufficientTextGapMm = 1500;

    private const double MinFreeAreaM2 = 0.5;
    private const double MaxFreeAreaM2 = 5;
    private const double MinFreeToRoomAreaRatio = 1.0 / 3;

    // Width of the central depth rectangle.
    private const double CentralStripWidthMm = 1000;

    // Search depth for choosing the text side.
    private const double MaxDepthMm = 5000;

    // A same-direction parallel line this close to the axis is a merge or duplicate partner, not an obstacle for the text.
    private const double SameAxisPerpMm = 300;

    internal readonly record struct PreparedLine(
        DimLine Line,
        IReadOnlyList<PlanWallAxes.Axis> GapObstacles,
        double OwnAxisFt,
        double RoomAreaFtSq,
        double WallDepthFt);

    private readonly record struct AxisObstacle(double X0, double Y0, double X1, double Y1, double HalfWidth);

    internal static double ObstaclePadFt(double lineLengthFt) => Math.Max(lineLengthFt, UnitManager.MmToFoot(MaxDepthMm));

    internal static List<DimLine> RecalculateCrowdingAndCrossings(IReadOnlyList<DimLine> lines, IReadOnlyList<PlanWallAxes.Axis> walls)
        => Refresh(lines, walls, null);

    internal static DimLine RecalculateCrowdingAndCrossings(DimLine line, IReadOnlyList<DimLine> lines, IReadOnlyList<PlanWallAxes.Axis> walls)
        => line.Score is null ? line : RecalculateCrowdingAndCrossings(Prepare(line, walls), lines);

    internal static DimLine RecalculateCrowdingAndCrossings(
        PreparedLine prepared, IReadOnlyList<DimLine> lines, IReadOnlyList<DimLine>? crowdingNeighbours = null)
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
            : PlanWallAxes.MeasureScoreGapMm(line.Span, prepared.GapObstacles, gapLines, weightedGap: true);
        double gap = DimLineScore.GapShare(gapMm);
        double crowding = Measure(prepared, crowdingNeighbours ?? lines);
        int crossings = CountCrossings(line, lines);
        return Math.Abs(gap - score.Gap) < 1e-9 && Math.Abs(crowding - score.Crowding) < 1e-9 && crossings == score.LineCrossings
            ? line
            : line with { Score = score with { Gap = gap, Crowding = crowding, LineCrossings = crossings } };
    }

    // A changed axis can affect Gap, and its outline can affect Crowding or LineCrossings.
    // Only reject disjoint along-spans: free depth can extend far beyond the text outline.
    internal static List<DimLine> RefreshAfterMerge(
        IReadOnlyList<DimLine> lines, List<DimLine> removed, DimLine merged, IReadOnlyList<PlanWallAxes.Axis> walls)
        => Refresh(lines, walls, line => ReferenceEquals(line, merged) || MayAffect(line, merged) || removed.Exists(other => MayAffect(line, other)));

    private static List<DimLine> Refresh(IReadOnlyList<DimLine> lines, IReadOnlyList<PlanWallAxes.Axis> walls, Func<DimLine, bool>? affected)
    {
        // Small sets cost less to scan. Index both the full axis (Gap) and its shortened,
        // one-sided text outline (Crowding and crossings), including unscored obstacles.
        if (lines.Count < 16)
        {
            return [.. lines.Select(line => affected?.Invoke(line) == false ? line : RecalculateCrowdingAndCrossings(line, lines, walls))];
        }

        double gapDepth = UnitManager.MmToFoot(DimLineScore.BestGapMm);
        var index = new PlanXyIndex(gapDepth);
        for (int i = 0; i < lines.Count; i++)
        {
            DimLine line = lines[i];
            LabelPoint start = PointAt(line, line.AlongMin);
            LabelPoint end = PointAt(line, line.AlongMax);
            XyBox axis = XyBox.FromCorners(start.X, start.Y, end.X, end.Y);
            index.Add(i, axis.Union(LineOutline(line, start, end).Bounds));
        }

        var result = new List<DimLine>(lines.Count);
        var neighbours = new List<DimLine>();
        void Collect(int i) => neighbours.Add(lines[i]);
        Action<int> visit = Collect;
        foreach (DimLine line in lines)
        {
            if (line.Score is not DimLineScore score || affected?.Invoke(line) == false)
            {
                result.Add(line);
                continue;
            }

            PreparedLine prepared = Prepare(line, walls);
            double depth = prepared.WallDepthFt + Math.Abs(prepared.OwnAxisFt - line.PerpOffset);
            double pad = Math.Max(depth, Math.Max(gapDepth, score.OutlineHeightFt)) + PlanWallAxes.ParallelEpsilon;
            neighbours.Clear();
            index.Visit(RoomLineCornerJoin.CreatePaddedBounds(line.Span, pad), visit);
            result.Add(RecalculateCrowdingAndCrossings(prepared, neighbours));
        }

        return result;
    }
    private static bool MayAffect(DimLine line, DimLine other)
    {
        if (SegmentMergePredicate.AreParallel(line.Direction, other.Direction) && IsObstacle(line, other))
        {
            return true;
        }

        LabelQuad outline = LineOutline(other, PointAt(other, other.AlongMin), PointAt(other, other.AlongMax));
        XyBox bounds = InLineFrame(line, outline, line.PerpOffset).Bounds;
        return bounds.MaxX >= line.AlongMin - PlanWallAxes.ParallelEpsilon && bounds.MinX <= line.AlongMax + PlanWallAxes.ParallelEpsilon;
    }

    internal static PreparedLine Prepare(DimLine line, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        double ownAxis = OwnAxisFt(line, walls);
        double roomArea = SumRoomArea(line);

        if (line.Length <= PlanWallAxes.ParallelEpsilon)
        {
            return new(line, walls, ownAxis, roomArea, 0);
        }

        // Beyond this depth both area scores have reached +1.
        double maxScoredArea = MaxFreeAreaM2 / UnitManager.FootSqToMeterSq(1);
        double depthLimit = Math.Max(maxScoredArea, roomArea) / line.Length;
        double wallDepth = MeasureDepth(
            BuildAxisObstacles(line, walls, ownAxis, depthLimit),
            BuildOutlineObstacles(line, walls, ownAxis, depthLimit, crowding: true),
            line.AlongMin, line.AlongMax, depthLimit, PlanWallAxes.ParallelEpsilon);
        return new(line, walls, ownAxis, roomArea, wallDepth);
    }

    private static double SumRoomArea(DimLine line)
    {
        if (line.EnteredRooms.Count == 0 && line.Rooms.Count <= 1)
        {
            return line.Rooms.Count == 0 ? 0 : line.Rooms[0].IsoperimetricAreaFtSq;
        }

        if (line.Rooms.Count == 0 && line.EnteredRooms.Count == 1)
        {
            return line.EnteredRooms[0].IsoperimetricAreaFtSq;
        }

        var roomIds = new HashSet<ElementId>();
        double area = 0;
        foreach (RoomRef room in line.Rooms.Concat(line.EnteredRooms))
        {
            if (roomIds.Add(room.Id))
            {
                area += room.IsoperimetricAreaFtSq;
            }
        }

        return area;
    }

    // Visible wall and column outlines in the line frame (x along the line, y depth from the own axis toward the shift); empty without outlines.
    // The line's own hosts are skipped: the wall the dimension measures never bounds its own free depth.
    private static LabelQuad[] BuildOutlineObstacles(
        DimLine line, IReadOnlyList<PlanWallAxes.Axis> walls, double ownAxis, double maxDepth, bool crowding = false)
    {
        if (walls is not OutlineObstacleSet set)
        {
            return [];
        }

        HashSet<long> own = line.BoundaryRawIds;
        var outlines = new List<LabelQuad>();
        foreach ((long hostId, LabelQuad quad) in set.Outlines(line.Direction, crowding))
        {
            if (own.Contains(hostId))
            {
                continue;
            }

            LabelQuad frame = InLineFrame(line, quad, ownAxis);
            XyBox bounds = frame.Bounds;
            if (bounds.MaxX > line.AlongMin && bounds.MinX < line.AlongMax && bounds.MaxY >= 0 && bounds.MinY < maxDepth)
            {
                outlines.Add(frame);
            }
        }

        return [.. outlines];
    }

    private static LabelQuad InLineFrame(DimLine line, LabelQuad outline, double origin)
    {
        var along = new LabelPoint(line.Direction.X, line.Direction.Y);
        var normal = new LabelPoint(line.ShiftNormal.X, line.ShiftNormal.Y);
        return new(
            new LabelPoint(outline.Center.Dot(along), outline.Center.Dot(normal) - origin),
            new LabelPoint(outline.Axis.Dot(along), outline.Axis.Dot(normal)),
            outline.HalfWidth,
            outline.HalfHeight);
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
        double ownAxis = OwnAxisFt(line, walls);
        double maxDepth = UnitManager.MmToFoot(MaxDepthMm);
        var obstacles = new List<AxisObstacle>(BuildAxisObstacles(line, walls, ownAxis, maxDepth));
        for (int i = 0; i < lines.Count; i++)
        {
            DimLine other = lines[i];
            if (!ReferenceEquals(other, line) && (line.TraceId <= 0 || other.TraceId != line.TraceId) && IsObstacle(line, other))
            {
                obstacles.Add(FrameAxis(line, PointAt(other, other.AlongMin), PointAt(other, other.AlongMax), ownAxis, 0));
            }
        }

        LabelQuad[] outlines = BuildOutlineObstacles(line, walls, ownAxis, maxDepth);
        double areaM2 = UnitManager.FootSqToMeterSq(MeasureIntersectionAreaFt(line, obstacles, outlines, maxDepth));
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
        LabelQuad outline = LineOutline(line, start, end);
        int count = 0;
        for (int i = 0; i < lines.Count; i++)
        {
            DimLine other = lines[i];
            if (other.TraceId == line.TraceId)
            {
                continue;
            }

            LabelPoint otherStart = PointAt(other, other.AlongMin);
            LabelPoint otherEnd = PointAt(other, other.AlongMax);
            if ((otherStart - start).Length > tolerance && (otherStart - end).Length > tolerance
                && (otherEnd - start).Length > tolerance && (otherEnd - end).Length > tolerance
                && outline.Intersects(LineOutline(other, otherStart, otherEnd)))
            {
                count++;
            }
        }

        return count;
    }

    private static LabelQuad LineOutline(DimLine line, LabelPoint start, LabelPoint end)
        => Outline(start, end, new LabelPoint(line.ShiftNormal.X, line.ShiftNormal.Y), line.Score?.OutlineHeightFt ?? 0);

    internal static double Measure(DimLine line, IReadOnlyList<DimLine> lines, IReadOnlyList<PlanWallAxes.Axis> walls)
        => Measure(Prepare(line, walls), lines);

    internal static double Measure(PreparedLine prepared, IReadOnlyList<DimLine> lines)
    {
        DimLine line = prepared.Line;
        double depth = prepared.WallDepthFt;
        for (int i = 0; i < lines.Count && depth > 0; i++)
        {
            DimLine other = lines[i];
            if (ReferenceEquals(other, line) || (line.TraceId > 0 && other.TraceId == line.TraceId)
                || IsSameAxisPartner(line, other, other.CenterPoint.DotProduct(line.ShiftNormal)))
            {
                continue;
            }

            LabelQuad outline = LineOutline(other, PointAt(other, other.AlongMin), PointAt(other, other.AlongMax));
            LabelQuad frame = InLineFrame(line, outline, prepared.OwnAxisFt);
            depth = Math.Min(depth, OutlineDepth(frame, line.AlongMin, line.AlongMax, PlanWallAxes.ParallelEpsilon));
        }

        double freeArea = line.Length * depth;
        double areaScore = 2 * DimLineScore.NormalizeRange(UnitManager.FootSqToMeterSq(freeArea), MinFreeAreaM2, MaxFreeAreaM2) - 1;
        double ratioScore = freeArea >= prepared.RoomAreaFtSq
            ? 1
            : 2 * DimLineScore.NormalizeRange(freeArea / prepared.RoomAreaFtSq, MinFreeToRoomAreaRatio, 1) - 1;
        return (areaScore + ratioScore) / 2;
    }

    // The mean axis of the own parallel walls: the average of their signed offsets along the shift normal.
    private static double OwnAxisFt(DimLine line, IReadOnlyList<PlanWallAxes.Axis> walls)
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

        return count == 0 ? line.PerpOffset : sum / count;
    }

    // Axis-only callers supply segments and half-widths in place of plan outlines.
    private static AxisObstacle[] BuildAxisObstacles(
        DimLine line, IReadOnlyList<PlanWallAxes.Axis> walls, double ownAxis, double depthLimit)
    {
        if (walls is OutlineObstacleSet)
        {
            return [];
        }

        HashSet<long> own = line.BoundaryRawIds;
        var obstacles = new List<AxisObstacle>();
        double pad = Math.Max(line.Length, depthLimit);
        for (int i = 0; i < walls.Count; i++)
        {
            PlanWallAxes.Axis wall = walls[i];
            var start = new LabelPoint(wall.Start.X, wall.Start.Y);
            var end = new LabelPoint(start.X + (wall.Direction.X * wall.Length), start.Y + (wall.Direction.Y * wall.Length));
            AxisObstacle framed = FrameAxis(line, start, end, ownAxis, wall.HalfWidth);
            double reach = pad + wall.HalfWidth;
            if (Math.Max(framed.X0, framed.X1) < line.AlongMin - reach || Math.Min(framed.X0, framed.X1) > line.AlongMax + reach
                || Math.Max(framed.Y0, framed.Y1) < -wall.HalfWidth || Math.Min(framed.Y0, framed.Y1) > reach)
            {
                continue;
            }

            if (own.Contains(wall.HostId) && !IsOwnCrossObstacle(line, wall, start, end))
            {
                continue;
            }

            obstacles.Add(framed);
        }

        return [.. obstacles];
    }

    // Text-side selection scores the depth over the central metre, limited by the tightest spot along the span.
    private static double MeasureIntersectionAreaFt(
        DimLine line, List<AxisObstacle> obstacles, LabelQuad[] outlines, double maxDepth)
    {
        double centre = (line.AlongMin + line.AlongMax) / 2;
        double half = UnitManager.MmToFoot(CentralStripWidthMm) / 2;
        double stripLow = Math.Max(line.AlongMin, centre - half);
        double stripHigh = Math.Min(line.AlongMax, centre + half);
        double minOverlap = UnitManager.MmToFoot(PlanWallAxes.OutlineOverlapMinMm);
        double centralDepth = MeasureDepth(obstacles, outlines, stripLow, stripHigh, maxDepth, minOverlap);
        double fullDepth = MeasureDepth(obstacles, outlines, line.AlongMin, line.AlongMax, maxDepth, minOverlap);

        // Both rectangles start on the own axis and the central strip lies inside the line span, so the intersection is the strip times the shallower depth.
        return (stripHigh - stripLow) * Math.Min(centralDepth, fullDepth);
    }

    // Depth of the free rectangle over [low, high]: the nearest obstacle outline (segment dilated by its half-width) in front of the own axis, capped by maxDepth.
    private static double MeasureDepth(
        IReadOnlyList<AxisObstacle> obstacles, LabelQuad[] outlines, double low, double high, double maxDepth, double minOverlap)
    {
        double depth = maxDepth;
        foreach (LabelQuad outline in outlines)
        {
            depth = Math.Min(depth, OutlineDepth(outline, low, high, minOverlap));
            if (depth == 0)
            {
                return 0;
            }
        }

        for (int i = 0; i < obstacles.Count; i++)
        {
            AxisObstacle obstacle = obstacles[i];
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

    private static double OutlineDepth(LabelQuad outline, double low, double high, double minOverlap)
    {
        XyBox bounds = outline.Bounds;
        double minX = Math.Max(bounds.MinX, low);
        double maxX = Math.Min(bounds.MaxX, high);
        bool axisInside = outline.HalfHeight <= PlanWallAxes.ParallelEpsilon
            && minX > low + PlanWallAxes.ParallelEpsilon && maxX < high - PlanWallAxes.ParallelEpsilon;
        if (minX > maxX || bounds.MaxY < 0 || (!axisInside && maxX - minX < minOverlap))
        {
            return double.PositiveInfinity;
        }

        if ((bounds.MinX >= low && bounds.MaxX <= high) || outline.Axis.X == 0 || outline.Axis.Y == 0)
        {
            return Math.Max(0, bounds.MinY);
        }

        // The clipped outline's depth extrema are on its edges.
        LabelPoint along = outline.Axis * outline.HalfWidth;
        LabelPoint up = outline.Up * outline.HalfHeight;
        ReadOnlySpan<LabelPoint> corners = stackalloc LabelPoint[]
        {
            outline.Center - along - up,
            outline.Center + along - up,
            outline.Center + along + up,
            outline.Center - along + up,
        };
        double minY = double.PositiveInfinity;
        double maxY = double.NegativeInfinity;
        LabelPoint previous = corners[^1];
        foreach (LabelPoint current in corners)
        {
            if (TryClipEdge(previous, current, low, high, out double startY, out double endY))
            {
                minY = Math.Min(minY, Math.Min(startY, endY));
                maxY = Math.Max(maxY, Math.Max(startY, endY));
            }

            previous = current;
        }

        return maxY < 0 ? double.PositiveInfinity : Math.Max(0, minY);
    }

    private static bool TryClipEdge(LabelPoint start, LabelPoint end, double low, double high, out double startY, out double endY)
    {
        if (start.X > end.X)
        {
            (start, end) = (end, start);
        }

        startY = start.Y;
        endY = end.Y;
        if (end.X < low || start.X > high)
        {
            return false;
        }

        if (start.X < low || end.X > high)
        {
            double slope = (end.Y - start.Y) / (end.X - start.X);
            startY += slope * Math.Max(0, low - start.X);
            endY -= slope * Math.Max(0, end.X - high);
        }

        return true;
    }

    private static AxisObstacle FrameAxis(DimLine line, LabelPoint start, LabelPoint end, double ownAxis, double halfWidth)
        => new(
            (start.X * line.Direction.X) + (start.Y * line.Direction.Y),
            (start.X * line.ShiftNormal.X) + (start.Y * line.ShiftNormal.Y) - ownAxis,
            (end.X * line.Direction.X) + (end.Y * line.Direction.Y),
            (end.X * line.ShiftNormal.X) + (end.Y * line.ShiftNormal.Y) - ownAxis,
            halfWidth);

    private static bool IsObstacle(DimLine line, DimLine other)
    {
        (double alongMin, double alongMax, double perp) = other.ProjectInto(line);
        double tolerance = UnitManager.MmToFoot(DimensionThresholds.CornerJoinMm);
        if (alongMax <= line.AlongMin + tolerance || alongMin >= line.AlongMax - tolerance)
        {
            return false;
        }

        return !IsSameAxisPartner(line, other, perp);
    }

    private static bool IsSameAxisPartner(DimLine line, DimLine other, double perp)
        => SegmentMergePredicate.AreParallel(line.Direction, other.Direction)
            && !other.HasOpposingShift(line)
            && Math.Abs(perp - line.PerpOffset) < UnitManager.MmToFoot(SameAxisPerpMm - 0.5);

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

    private static LabelPoint PointAt(DimLine line, double along)
    {
        var point = RoomLineCornerJoin.GetPointAt(line.Span, along);
        return new(point.X, point.Y);
    }
}
