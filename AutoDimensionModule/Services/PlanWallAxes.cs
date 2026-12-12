using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PlanWallAxes
{
    // An outline must overlap the line by at least this much to bound the gap.
    internal const double OutlineOverlapMinMm = 10;

    internal const double ParallelEpsilon = 1e-9;

    internal readonly record struct Axis(XYZ Start, XYZ Direction, double Length, double HalfWidth, long HostId = 0)
    {
        internal bool IsAuxiliary { get; init; }
    }

    internal readonly record struct AxisHit(double Distance, Axis Axis)
    {
        internal long HostId => Axis.HostId;
    }


    internal static bool AreAllWallAxesWithinLimit(IReadOnlyList<double> axes, double newPerp)
        => axes.All(axis => IsWithinWallAxisLimit(Math.Abs(newPerp - axis)));

    internal static double CalculateWallGap(Axis wall, XYZ shiftNormal, double perpOffset)
        => Math.Abs(CalculateSignedWallGap(wall, shiftNormal, perpOffset));

    internal static bool IsParallelToLine(Axis wall, XYZ shiftNormal)
        => SegmentMergePredicate.ArePerpendicular(shiftNormal, wall.Direction);

    internal static double CalculateSignedWallGap(Axis wall, XYZ shiftNormal, double perpOffset)
    {
        if (IsParallelToLine(wall, shiftNormal))
        {
            return wall.Start.DotProduct(shiftNormal) - perpOffset;
        }

        if (SegmentMergePredicate.AreParallel(shiftNormal, wall.Direction))
        {
            double p1 = wall.Start.DotProduct(shiftNormal);
            double p2 = p1 + (wall.Direction.DotProduct(shiftNormal) * wall.Length);
            double min = Math.Min(p1, p2);
            double max = Math.Max(p1, p2);
            return perpOffset < min ? min - perpOffset : perpOffset > max ? max - perpOffset : 0;
        }

        return 0;
    }

    internal readonly record struct WallDistanceSummary(
        (Axis Wall, double Gap)? BeyondLimit,
        double MaxPos,
        Axis PosWall,
        double MaxNeg,
        Axis NegWall);

    internal static (Axis Wall, double Gap)? FindOwnWallBeyondLimit(IEnumerable<Axis> ownWalls, XYZ shiftNormal, double newPerp, double limitMm)
        => InspectWallDistance(ownWalls, shiftNormal, newPerp, limitMm).BeyondLimit;

    internal static WallDistanceSummary InspectWallDistance(IEnumerable<Axis> ownWalls, XYZ shiftNormal, double newPerp, double limitMm)
    {
        double maxPos = 0;
        double maxNeg = 0;
        Axis posWall = default;
        Axis negWall = default;
        foreach (Axis wall in ownWalls)
        {
            if (wall.IsAuxiliary)
            {
                continue;
            }

            double signedGap = CalculateSignedWallGap(wall, shiftNormal, newPerp);
            double gap = Math.Abs(signedGap);
            if (gap > 0 && !IsWithinWallAxisLimit(gap, limitMm))
            {
                return new WallDistanceSummary((wall, gap), maxPos, posWall, maxNeg, negWall);
            }

            if (!IsParallelToLine(wall, shiftNormal))
            {
                continue;
            }

            if (signedGap > ParallelEpsilon && signedGap > maxPos)
            {
                maxPos = signedGap;
                posWall = wall;
            }
            else if (-signedGap > ParallelEpsilon && -signedGap > maxNeg)
            {
                maxNeg = -signedGap;
                negWall = wall;
            }
        }

        double span = OppositeSpan(maxPos, maxNeg);
        (Axis Wall, double Gap)? spanViolation = span > 0 && !IsWithinWallAxisLimit(span, limitMm)
            ? (maxPos >= maxNeg ? posWall : negWall, span)
            : null;
        return new WallDistanceSummary(spanViolation, maxPos, posWall, maxNeg, negWall);
    }

    // Wall-to-wall span across the axis for non-Auxiliary walls parallel to the line; 0 while all parallel walls lie on one side.
    internal static double OppositeSpan(IEnumerable<Axis> walls, XYZ shiftNormal, double perpOffset)
    {
        double maxPos = 0;
        double maxNeg = 0;
        UpdateParallelSideExtremes(walls, shiftNormal, perpOffset, ref maxPos, ref maxNeg);
        return OppositeSpan(maxPos, maxNeg);
    }

    internal static void UpdateParallelSideExtremes(IEnumerable<Axis> walls, XYZ shiftNormal, double perpOffset, ref double maxPos, ref double maxNeg)
    {
        foreach (Axis wall in walls)
        {
            if (!wall.IsAuxiliary && IsParallelToLine(wall, shiftNormal))
            {
                UpdateSideExtremes(CalculateSignedWallGap(wall, shiftNormal, perpOffset), ref maxPos, ref maxNeg);
            }
        }
    }

    internal static bool IsAuxiliaryHost(IEnumerable<Axis> hostAxes)
        => hostAxes.Aggregate((Any: false, All: true), static (acc, wall) => (true, acc.All && wall.IsAuxiliary)) is (true, true);

    internal static bool IsFarAuxiliaryHost(ILookup<long, Axis>? wallAxes, long hostId, DimLine line)
        => wallAxes is not null && hostId != 0
            && IsFarAuxiliaryHost(wallAxes[hostId], line.ShiftNormal, line.PerpOffset, DimensionThresholds.OwnWallMaxMm);

    internal static bool IsFarAuxiliaryHost(IEnumerable<Axis> hostAxes, XYZ shiftNormal, double perpOffset, double limitMm)
    {
        bool any = false;
        double minGap = double.MaxValue;
        foreach (Axis wall in hostAxes)
        {
            if (!wall.IsAuxiliary)
            {
                return false;
            }

            any = true;
            minGap = Math.Min(minGap, CalculateWallGap(wall, shiftNormal, perpOffset));
        }

        return any && !IsWithinWallAxisLimit(minGap, limitMm);
    }

    internal static double OppositeSpan(double maxPos, double maxNeg) => maxPos > 0 && maxNeg > 0 ? maxPos + maxNeg : 0;

    // Rejects only a span the added walls themselves widened past the limit; an already wide span is not blamed on them.
    internal static bool WidensSpanBeyondLimit(double spanBefore, double spanAfter, double limitMm)
        => spanAfter > spanBefore && !IsWithinWallAxisLimit(spanAfter, limitMm);

    internal static void UpdateSideExtremes(double signedGap, ref double maxPos, ref double maxNeg)
    {
        if (signedGap > ParallelEpsilon && signedGap > maxPos)
        {
            maxPos = signedGap;
        }
        else if (-signedGap > ParallelEpsilon && -signedGap > maxNeg)
        {
            maxNeg = -signedGap;
        }
    }

    internal static bool IsWithinWallAxisLimit(double perpDistance, double limitMm) =>
        UnitManager.FootToWholeMm(perpDistance) <= limitMm;

    internal static bool IsWithinWallAxisLimit(double perpDistance) =>
        IsWithinWallAxisLimit(perpDistance, DimensionThresholds.ParallelWallAxisMaxMm);

    // Distance from an axis to the face of a wall (0 inside the wall body).
    internal static double WallFaceGap(double axisPerp, double wallPerp, double halfWidth)
        => Math.Max(0, Math.Abs(axisPerp - wallPerp) - halfWidth);

    internal readonly record struct ParallelWallBlock(Axis Wall, double Gap, int BoundMm);

    internal static ParallelWallBlock? FindBlockingParallelWall(
        RoomLineCornerJoin.AxisSpan axis,
        RoomLineCornerJoin.AxisSpan frame,
        RoomLineCornerJoin.AxisSpan item,
        IReadOnlyList<Axis> walls,
        double limitMm,
        double? behindLimitMm = null,
        int normalSign = 1)
    {
        bool frameMoved = HasAxisMoved(axis, frame);
        bool itemMoved = HasAxisMoved(axis, item);
        if (!frameMoved && !itemMoved)
        {
            return null;
        }

        ParallelWallBlock? blocking = null;
        foreach (Axis wall in walls)
        {
            if (!SegmentMergePredicate.ArePerpendicular(axis.ShiftNormal, wall.Direction))
            {
                continue;
            }

            double wallPerp = wall.Start.DotProduct(axis.ShiftNormal);
            double gap = WallFaceGap(axis.PerpOffset, wallPerp, wall.HalfWidth);
            int gapMm = (int)UnitManager.FootToWholeMm(gap);
            // A wall ahead along the shift normal or on Revit's text side keeps limitMm; behind on the non-text side keeps behindLimitMm (when given).
            double resolvedLimit = DimensionThresholds.ResolveMergeAxisClearanceMm(axis.ShiftNormal.X, axis.ShiftNormal.Y, axis.PerpOffset, wallPerp, normalSign, limitMm, behindLimitMm ?? limitMm);
            int limitBound = (int)Math.Round(resolvedLimit, MidpointRounding.AwayFromZero);
            if (gapMm >= limitBound || (blocking is not null && gap >= blocking.Value.Gap))
            {
                continue;
            }

            (double wallMin, double wallMax) = ProjectWallAlongLine(axis, wall);
            int boundMm = CalculatePairWallLimitMm(axis, frame, item, frameMoved, itemMoved, wallMin, wallMax, wallPerp, limitBound, wall.HalfWidth);
            if (boundMm == 0 && OverlapsAnyLine(frame, item, wallMin, wallMax))
            {
                boundMm = limitBound;
            }

            if (gapMm < boundMm)
            {
                blocking = new ParallelWallBlock(wall, gap, boundMm);
            }
        }

        return blocking;
    }

    internal readonly record struct WallCoverage(double Score, int Count, IReadOnlyList<long> Ids)
    {
        internal string Describe() => "ids " + string.Join(",", Ids) + ", count " + Count;
    }

    internal static double CalculateWallSeparationScore(RoomLineCornerJoin.AxisSpan first, RoomLineCornerJoin.AxisSpan second, IReadOnlyList<Axis> walls)
        => MeasureWallsBetween(first, second, walls).Score;

    // Количество видимых стен (параллельных, перпендикулярных или диагональных), полностью разделяющих две линии:
    // 0 стен -> +1, 1 стена -> 0, 2 и более -> -1. Коллинеарные участки на одной оси объединяются в одну стену.
    internal static WallCoverage MeasureWallsBetween(RoomLineCornerJoin.AxisSpan first, RoomLineCornerJoin.AxisSpan second, IReadOnlyList<Axis> walls)
    {
        if (walls.Count == 0)
        {
            return new(1, 0, []);
        }

        double a0x = (first.Direction.X * first.AlongMin) + (first.ShiftNormal.X * first.PerpOffset);
        double a0y = (first.Direction.Y * first.AlongMin) + (first.ShiftNormal.Y * first.PerpOffset);
        double a1x = (first.Direction.X * first.AlongMax) + (first.ShiftNormal.X * first.PerpOffset);
        double a1y = (first.Direction.Y * first.AlongMax) + (first.ShiftNormal.Y * first.PerpOffset);
        double b0x = (second.Direction.X * second.AlongMin) + (second.ShiftNormal.X * second.PerpOffset);
        double b0y = (second.Direction.Y * second.AlongMin) + (second.ShiftNormal.Y * second.PerpOffset);
        double b1x = (second.Direction.X * second.AlongMax) + (second.ShiftNormal.X * second.PerpOffset);
        double b1y = (second.Direction.Y * second.AlongMax) + (second.ShiftNormal.Y * second.PerpOffset);

        double boxMinX = Math.Min(Math.Min(a0x, a1x), Math.Min(b0x, b1x));
        double boxMaxX = Math.Max(Math.Max(a0x, a1x), Math.Max(b0x, b1x));
        double boxMinY = Math.Min(Math.Min(a0y, a1y), Math.Min(b0y, b1y));
        double boxMaxY = Math.Max(Math.Max(a0y, a1y), Math.Max(b0y, b1y));

        const double coverTol = 1e-4;
        Dictionary<(long AngleKey, long OffsetKey), CollinearWallGroup>? groups = null;
        HashSet<(long AngleKey, long OffsetKey)>? fullLines = null;
        List<long>? fullIds = null;

        foreach (Axis wall in walls)
        {
            if (wall.Length <= coverTol)
            {
                continue;
            }

            double dirLen = Math.Sqrt((wall.Direction.X * wall.Direction.X) + (wall.Direction.Y * wall.Direction.Y));
            if (dirLen <= ParallelEpsilon)
            {
                continue;
            }

            double dx = wall.Direction.X / dirLen;
            double dy = wall.Direction.Y / dirLen;
            double w0x = wall.Start.X;
            double w0y = wall.Start.Y;
            double w1x = w0x + (dx * wall.Length);
            double w1y = w0y + (dy * wall.Length);

            if (Math.Max(w0x, w1x) < boxMinX - coverTol
                || Math.Min(w0x, w1x) > boxMaxX + coverTol
                || Math.Max(w0y, w1y) < boxMinY - coverTol
                || Math.Min(w0y, w1y) > boxMaxY + coverTol)
            {
                continue;
            }

            // Каноническое направление оси стены: одинаковое для соосных участков независимо от порядка концов.
            if (dx < -ParallelEpsilon || (Math.Abs(dx) <= ParallelEpsilon && dy < 0))
            {
                dx = -dx;
                dy = -dy;
            }

            double nx = -dy;
            double ny = dx;
            double lineOffset = (w0x * nx) + (w0y * ny);

            double sa0 = (a0x * nx) + (a0y * ny) - lineOffset;
            double sa1 = (a1x * nx) + (a1y * ny) - lineOffset;
            double sb0 = (b0x * nx) + (b0y * ny) - lineOffset;
            double sb1 = (b1x * nx) + (b1y * ny) - lineOffset;

            double aMin = Math.Min(sa0, sa1);
            double aMax = Math.Max(sa0, sa1);
            double bMin = Math.Min(sb0, sb1);
            double bMax = Math.Max(sb0, sb1);

            bool opposite = (UnitManager.FootToWholeMm(aMin) > 0 && UnitManager.FootToWholeMm(-bMax) > 0)
                || (UnitManager.FootToWholeMm(-aMax) > 0 && UnitManager.FootToWholeMm(bMin) > 0);
            if (!opposite)
            {
                continue;
            }

            double ua0 = (a0x * dx) + (a0y * dy);
            double ua1 = (a1x * dx) + (a1y * dy);
            double ub0 = (b0x * dx) + (b0y * dy);
            double ub1 = (b1x * dx) + (b1y * dy);

            double c00 = CrossAlong(ua0, sa0, ub0, sb0);
            double c01 = CrossAlong(ua0, sa0, ub1, sb1);
            double c10 = CrossAlong(ua1, sa1, ub0, sb0);
            double c11 = CrossAlong(ua1, sa1, ub1, sb1);
            double reqMin = Math.Min(Math.Min(c00, c01), Math.Min(c10, c11));
            double reqMax = Math.Max(Math.Max(c00, c01), Math.Max(c10, c11));

            double p0 = (w0x * dx) + (w0y * dy);
            double p1 = (w1x * dx) + (w1y * dy);
            double segMin = Math.Min(p0, p1);
            double segMax = Math.Max(p0, p1);

            if (segMax < reqMin - coverTol || segMin > reqMax + coverTol)
            {
                continue;
            }

            long angleKey = (long)Math.Round(Math.Atan2(dy, dx) * 10000.0);
            long offsetKey = (long)Math.Round(UnitManager.FootToMm(lineOffset));
            // Склеиваем границу ветвления ±π/2, чтобы вертикальные соосные стены с микронаклоном попадали в одну группу.
            if (angleKey == -15708)
            {
                angleKey = 15708;
                offsetKey = -offsetKey;
            }

            (long AngleKey, long OffsetKey) key = (angleKey, offsetKey);

            if (fullLines is not null && fullLines.Contains(key))
            {
                continue;
            }

            if (segMin <= reqMin + coverTol && segMax >= reqMax - coverTol)
            {
                fullLines ??= [];
                fullLines.Add(key);
                groups?.Remove(key);
                fullIds ??= [];
                if (!fullIds.Contains(wall.HostId))
                {
                    fullIds.Add(wall.HostId);
                }

                continue;
            }

            groups ??= [];
            if (!groups.TryGetValue(key, out CollinearWallGroup? group))
            {
                group = new CollinearWallGroup(reqMin, reqMax);
                groups[key] = group;
            }

            group.Segments.Add((segMin, segMax, wall.HostId));
        }

        int count = fullLines?.Count ?? 0;
        if (groups is not null)
        {
            foreach (KeyValuePair<(long AngleKey, long OffsetKey), CollinearWallGroup> entry in groups)
            {
                if (fullLines is not null && fullLines.Contains(entry.Key))
                {
                    continue;
                }

                if (entry.Value.Covers(coverTol, out List<long>? usedIds))
                {
                    count++;
                    fullIds ??= [];
                    foreach (long id in usedIds)
                    {
                        if (!fullIds.Contains(id))
                        {
                            fullIds.Add(id);
                        }
                    }
                }
            }
        }

        double score = Math.Max(-1.0, 1.0 - count);
        return new(score, count, fullIds ?? (IReadOnlyList<long>)[]);
    }

    private static double CrossAlong(double ua, double sa, double ub, double sb)
    {
        double absA = Math.Abs(sa);
        double absB = Math.Abs(sb);
        return ((absB * ua) + (absA * ub)) / (absA + absB);
    }

    private sealed class CollinearWallGroup(double reqMin, double reqMax)
    {
        internal List<(double Min, double Max, long HostId)> Segments { get; } = [];

        internal bool Covers(double tol, out List<long> usedIds)
        {
            usedIds = [];
            if (Segments.Count < 2)
            {
                return false;
            }

            Segments.Sort(static (left, right) => left.Min.CompareTo(right.Min));
            double reached = double.NegativeInfinity;
            bool started = false;
            foreach ((double min, double max, long hostId) in Segments)
            {
                // The first segment must reach the start of the required range, each next one the end reached so far.
                if (min > (started ? reached : reqMin) + tol)
                {
                    return false;
                }

                started = true;
                if (max > reached)
                {
                    reached = max;
                    if (!usedIds.Contains(hostId))
                    {
                        usedIds.Add(hostId);
                    }

                    if (reached >= reqMax - tol)
                    {
                        return true;
                    }
                }
            }

            return started && reached >= reqMax - tol;
        }
    }

    private static bool OverlapsAlong(RoomLineCornerJoin.AxisSpan line, double wallMin, double wallMax)
        => UnitManager.FootToWholeMm(Math.Min(wallMax, line.AlongMax) - Math.Max(wallMin, line.AlongMin)) > 0;

    internal static bool FacesLine(RoomLineCornerJoin.AxisSpan line, Axis wall)
    {
        (double wallMin, double wallMax) = ProjectWallAlongLine(line, wall);
        return OverlapsAlong(line, wallMin, wallMax);
    }

    internal static bool FacesPair(RoomLineCornerJoin.AxisSpan frame, RoomLineCornerJoin.AxisSpan item, Axis wall)
        => FacesLine(frame, wall) || FacesLine(item, wall);

    private static bool OverlapsAnyLine(RoomLineCornerJoin.AxisSpan frame, RoomLineCornerJoin.AxisSpan item, double wallMin, double wallMax)
        => OverlapsAlong(frame, wallMin, wallMax) || OverlapsAlong(item, wallMin, wallMax);

    private static bool HasAxisMoved(RoomLineCornerJoin.AxisSpan axis, RoomLineCornerJoin.AxisSpan line)
        => UnitManager.FootToWholeMm(Math.Abs(axis.PerpOffset - line.PerpOffset)) > 0;

    // The near-parents rule is defined here once, for the axis check (CalculatePairWallLimitMm) and for the candidate axis (RoomMergePair.FindWallFloorOffset):
    // a parent is near when it runs along the wall and its face gap is above 0 and below the limit; the axis of two near parents keeps the floor bound.
    internal static bool IsNearParentGap(int gapMm, int limitBound) => gapMm > 0 && gapMm < limitBound;

    internal static int NearParentsBoundMm(int farthestNearMm, int limitBound)
        => Math.Min(limitBound, Math.Max(farthestNearMm, (int)DimensionThresholds.MergeWallFloorMm));

    private static int CalculatePairWallLimitMm(
        RoomLineCornerJoin.AxisSpan axis,
        RoomLineCornerJoin.AxisSpan frame,
        RoomLineCornerJoin.AxisSpan item,
        bool frameMoved,
        bool itemMoved,
        double wallMin,
        double wallMax,
        double wallPerp,
        int limitBound,
        double wallHalfWidth)
    {
        int? closestPriorMm = null;
        int farthestNearMm = 0;
        int nearCount = 0;
        bool movedParentCrossesWall = false;
        for (int i = 0; i < 2; i++)
        {
            RoomLineCornerJoin.AxisSpan line = i == 0 ? frame : item;
            bool moved = i == 0 ? frameMoved : itemMoved;
            if (!OverlapsAlong(line, wallMin, wallMax))
            {
                continue;
            }

            double priorOffset = line.PerpOffset - wallPerp;
            double newOffset = axis.PerpOffset - wallPerp;
            int priorSign = Math.Sign(priorOffset);
            int newSign = Math.Sign(newOffset);
            int priorMm = (int)UnitManager.FootToWholeMm(WallFaceGap(line.PerpOffset, wallPerp, wallHalfWidth));
            if (IsNearParentGap(priorMm, limitBound))
            {
                nearCount++;
                farthestNearMm = Math.Max(farthestNearMm, priorMm);
            }

            if (priorSign != 0 && newSign != 0 && priorSign != newSign)
            {
                movedParentCrossesWall |= moved;
                continue;
            }

            if (priorMm == 0 || (closestPriorMm is int have && priorMm >= have))
            {
                continue;
            }

            closestPriorMm = priorMm;
        }

        // Crossing the wall takes the full limit, unless both parents already stand inside it: then the axis is no closer than the farther of them
        // and never closer than MergeWallFloorMm (the side limit caps the floor, so the rule is never stricter than the full limit).
        if (movedParentCrossesWall)
        {
            return nearCount == 2 ? NearParentsBoundMm(farthestNearMm, limitBound) : limitBound;
        }

        return closestPriorMm is int prior ? Math.Min(prior, limitBound) : 0;
    }

    private static (double Min, double Max) ProjectWallAlongLine(RoomLineCornerJoin.AxisSpan line, Axis wall)
    {
        double along0 = wall.Start.DotProduct(line.Direction);
        double along1 = along0 + (wall.Length * wall.Direction.DotProduct(line.Direction));
        return (Math.Min(along0, along1), Math.Max(along0, along1));
    }

    internal static double? FindNearestParallelAxisOffset(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> walls)
    {
        double? bestGap = null;
        double? bestPerp = null;
        foreach (Axis wall in walls)
        {
            if (!SegmentMergePredicate.ArePerpendicular(line.ShiftNormal, wall.Direction))
            {
                continue;
            }

            double perp = wall.Start.DotProduct(line.ShiftNormal);
            double gap = Math.Abs(perp - line.PerpOffset);
            if (bestGap is not null && gap >= bestGap.Value)
            {
                continue;
            }

            (double wallMin, double wallMax) = ProjectWallAlongLine(line, wall);
            if (wallMax < line.AlongMin || wallMin > line.AlongMax)
            {
                continue;
            }

            bestGap = gap;
            bestPerp = perp;
        }

        return bestPerp;
    }

    private const int MeanGapCapMm = 10_000;

    internal static int MeasureMeanAxisGapMm(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> walls)
        => MeasureWallDepthMm(line, walls, crossWalls: false);

    // Score Gap and Proportion: non-parallel walls at any angle also count, by their axis and near end face.
    internal static int MeasureScoreGapMm(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> obstacles, IEnumerable<Axis>? extraObstacles = null)
        => MeasureWallDepthMm(line, obstacles, crossWalls: true, extraObstacles);

    internal static Axis ToAxis(DimLine line)
        => new(RoomLineCornerJoin.GetPointAt(line.Span, line.AlongMin), line.Direction, line.Length, 0);

    internal static bool HasObstacleAhead(RoomLineCornerJoin.AxisSpan line, Axis obstacle, bool crossWalls)
        => TryAppendDepthSegments(line, obstacle, crossWalls, boundary: null);

    internal static bool HasPlacementClearance(DimLine line, IReadOnlyList<Axis> walls, IReadOnlyList<DimLine> dimensionLines, double minClearanceMm = 1000)
    {
        foreach (Axis obstacle in ShiftObstacles(line, walls, dimensionLines))
        {
            if (!TryProjectAxis(line.Span, obstacle, out var projection))
            {
                continue;
            }

            (double u1, double u2, double v1, double v2) = projection;
            double start = Math.Max(line.AlongMin, u1);
            double finish = Math.Min(line.AlongMax, u2);
            if (finish <= start)
            {
                continue;
            }

            double slope = (v2 - v1) / (u2 - u1);
            double near = Math.Min(v1 + slope * (start - u1), v1 + slope * (finish - u1));
            double far = Math.Max(v1 + slope * (start - u1), v1 + slope * (finish - u1));
            if (far >= -ParallelEpsilon && near < UnitManager.MmToFoot(minClearanceMm) - ParallelEpsilon)
            {
                return false;
            }
        }

        return true;
    }

    internal static bool HasMovementClearance(DimLine before, DimLine after, IReadOnlyList<Axis> walls, IReadOnlyList<DimLine> dimensionLines)
    {
        double shift = after.ProjectInto(before).PerpOffset - before.PerpOffset;
        if (Math.Abs(shift) < ParallelEpsilon)
        {
            return true;
        }
        DimLine toward = shift < 0 ? before with { ShiftNormal = before.ShiftNormal.Negate(), PerpOffset = -before.PerpOffset } : before;
        // A move longer than the usual 1000 mm needs that much free space ahead, otherwise the line could jump across an obstacle.
        return HasPlacementClearance(toward, walls, dimensionLines, Math.Max(1000, UnitManager.FootToMm(Math.Abs(shift))));
    }

    internal static int MeasureShiftDepthMm(DimLine line, IReadOnlyList<Axis> walls, IReadOnlyList<DimLine> dimensionLines)
        => MeasureWallDepthMm(line.Span, walls, crossWalls: false, DimensionLineAxes(line, dimensionLines));

    private static IEnumerable<Axis> ShiftObstacles(DimLine line, IReadOnlyList<Axis> walls, IReadOnlyList<DimLine> dimensionLines) =>
        walls.Concat(DimensionLineAxes(line, dimensionLines));

    private static IEnumerable<Axis> DimensionLineAxes(DimLine line, IReadOnlyList<DimLine> dimensionLines) =>
        dimensionLines
            .Where(other => !ReferenceEquals(line, other) && (line.TraceId <= 0 || line.TraceId != other.TraceId))
            .Select(ToAxis);

    private static bool TryProjectAxis(RoomLineCornerJoin.AxisSpan line, Axis wall, out (double U1, double U2, double V1, double V2) projection)
    {
        projection = default;
        return VectorHelper.IsParallel(line.Direction, wall.Direction)
            && TryProjectSegment(line, wall.Start, wall.Start + wall.Direction * wall.Length, out projection);
    }

    private static bool TryProjectSegment(RoomLineCornerJoin.AxisSpan line, XYZ a, XYZ b, out (double U1, double U2, double V1, double V2) projection)
    {
        double u1 = a.DotProduct(line.Direction);
        double u2 = b.DotProduct(line.Direction);
        double v1 = a.DotProduct(line.ShiftNormal) - line.PerpOffset;
        double v2 = b.DotProduct(line.ShiftNormal) - line.PerpOffset;
        projection = u1 <= u2 ? (u1, u2, v1, v2) : (u2, u1, v2, v1);
        return Math.Abs(u1 - u2) > ParallelEpsilon;
    }

    private static int MeasureWallDepthMm(RoomLineCornerJoin.AxisSpan line, IEnumerable<Axis> walls, bool crossWalls, IEnumerable<Axis>? extraObstacles = null)
    {
        double depth = MeasureWallDepthFt(line, walls, crossWalls, extraObstacles);
        return double.IsPositiveInfinity(depth) ? int.MaxValue : (int)UnitManager.FootToWholeMm(depth);
    }

    internal static double MeasureTextGapMm(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> obstacles)
        => Math.Min(MeanGapCapMm, UnitManager.FootToMm(MeasureWallDepthFt(line, obstacles, crossWalls: true)));

    private static double MeasureWallDepthFt(RoomLineCornerJoin.AxisSpan line, IEnumerable<Axis> walls, bool crossWalls, IEnumerable<Axis>? extraObstacles = null)
    {
        if (line.Length <= 0)
        {
            return double.PositiveInfinity;
        }

        List<MeanDepthProfile.Span> boundary = [];
        if (walls is OutlineObstacleSet outlines)
        {
            foreach ((_, LabelQuad frame) in outlines.Outlines(line.Direction))
            {
                AppendOutlineDepthSegments(line, frame, boundary);
            }
        }
        else
        {
            foreach (Axis wall in walls)
            {
                TryAppendDepthSegments(line, wall, crossWalls, boundary);
            }
        }

        if (extraObstacles is not null)
        {
            foreach (Axis obstacle in extraObstacles)
            {
                TryAppendDepthSegments(line, obstacle, crossWalls, boundary);
            }
        }

        double limit = UnitManager.MmToFoot(MeanGapCapMm);
        double probeStep = UnitManager.MmToFoot(DimensionThresholds.AlongProbeStepMm);
        return MeanDepthProfile.MeasureMeanDepth(boundary, line.AlongMin, line.AlongMax, limit, probeStep).Depth;
    }

    // The gap to a visible wall or column is the depth to its outline: the four edges in front of the line.
    // An elongated outline (a wall) the line axis passes through is the host the line sits on or a wall it crosses: it bounds nothing here.
    // A compact one (a column) on the axis closes the gap to zero over its width. An outline overlapping the line by less than 10 mm is ignored.
    private static void AppendOutlineDepthSegments(RoomLineCornerJoin.AxisSpan line, LabelQuad frame, List<MeanDepthProfile.Span> boundary)
    {
        LabelPoint[] corners = frame.Corners();
        var points = new XYZ[4];
        double min = double.MaxValue, max = double.MinValue, minU = double.MaxValue, maxU = double.MinValue;
        for (int i = 0; i < 4; i++)
        {
            points[i] = new XYZ(corners[i].X, corners[i].Y, 0);
            double v = points[i].DotProduct(line.ShiftNormal) - line.PerpOffset;
            double u = points[i].DotProduct(line.Direction);
            min = Math.Min(min, v);
            max = Math.Max(max, v);
            minU = Math.Min(minU, u);
            maxU = Math.Max(maxU, u);
        }

        double start = Math.Max(line.AlongMin, minU);
        double finish = Math.Min(line.AlongMax, maxU);
        if (max <= ParallelEpsilon || finish - start < UnitManager.MmToFoot(OutlineOverlapMinMm))
        {
            return;
        }

        if (min < -ParallelEpsilon)
        {
            bool compact = Math.Max(frame.HalfWidth, frame.HalfHeight) < 2 * Math.Min(frame.HalfWidth, frame.HalfHeight);
            if (compact)
            {
                boundary.Add(new(start, finish, 0, 0));
            }

            return;
        }

        if (frame.HalfHeight <= ParallelEpsilon)
        {
            if (TryClipDepthSegment(line, points[0], points[1], out MeanDepthProfile.Span span))
            {
                boundary.Add(span);
            }

            return;
        }

        for (int i = 0; i < 4; i++)
        {
            if (TryClipDepthSegment(line, points[i], points[(i + 1) % 4], out MeanDepthProfile.Span span))
            {
                boundary.Add(span);
            }
        }
    }

    // При boundary != null добавляет отрезки глубины; при boundary == null только проверяет наличие препятствия впереди.
    private static bool TryAppendDepthSegments(RoomLineCornerJoin.AxisSpan line, Axis wall, bool crossWalls, List<MeanDepthProfile.Span>? boundary)
    {
        bool parallel = VectorHelper.IsParallel(line.Direction, wall.Direction);
        if (!parallel && !crossWalls)
        {
            return false;
        }

        XYZ end = wall.Start + wall.Direction * wall.Length;
        if (TryClipDepthSegment(line, wall.Start, end, out MeanDepthProfile.Span axisSpan))
        {
            if (boundary is null)
            {
                return true;
            }

            boundary.Add(axisSpan);
        }

        // Any angle: the axis plus the near end face (its thickness); the far face hides behind the wall body.
        if (!parallel && wall.HalfWidth > 0)
        {
            XYZ near = wall.Start.DotProduct(line.ShiftNormal) <= end.DotProduct(line.ShiftNormal) ? wall.Start : end;
            XYZ side = new XYZ(-wall.Direction.Y, wall.Direction.X, 0) * wall.HalfWidth;
            if (TryClipDepthSegment(line, near - side, near + side, out MeanDepthProfile.Span endSpan))
            {
                if (boundary is null)
                {
                    return true;
                }

                boundary.Add(endSpan);
            }
        }

        return false;
    }

    // Keeps only the part in front of the line (v > ParallelEpsilon), so a wall that reaches the line rises from zero depth there.

    private static bool TryClipDepthSegment(RoomLineCornerJoin.AxisSpan line, XYZ a, XYZ b, out MeanDepthProfile.Span span)
    {
        span = default;
        if (!TryProjectSegment(line, a, b, out var projection))
        {
            return false;
        }

        (double u1, double u2, double v1, double v2) = projection;
        if (Math.Max(v1, v2) <= ParallelEpsilon)
        {
            return false;
        }

        double start = Math.Max(line.AlongMin, u1);
        double finish = Math.Min(line.AlongMax, u2);
        double slope = (v2 - v1) / (u2 - u1);
        if (v1 < 0 && v2 > 0)
        {
            start = Math.Max(start, u1 - v1 / slope);
        }
        else if (v2 < 0 && v1 > 0)
        {
            finish = Math.Min(finish, u1 - v1 / slope);
        }

        if (finish - start <= ParallelEpsilon)
        {
            return false;
        }

        span = new(start, finish, v1 + slope * (start - u1), v1 + slope * (finish - u1));
        return true;
    }

    internal static AxisHit? FindNearestAxisAlongRay(
        RoomLineCornerJoin.AxisSpan line,
        double along,
        XYZ rayDirection,
        IReadOnlyList<Axis> targets,
        double? minHalfWidth = null)
    {
        XYZ rayOrigin = RoomLineCornerJoin.GetPointAt(line, along);
        AxisHit? nearest = null;

        foreach (Axis target in targets)
        {
            if (minHalfWidth is { } min && target.HalfWidth <= min)
            {
                continue;
            }

            if (!SegmentMergePredicate.ArePerpendicular(rayDirection, target.Direction))
            {
                continue;
            }

            double? distance = PlanarMath.RayHitDistance(
                rayOrigin,
                rayDirection,
                target.Start,
                target.Direction,
                target.Length,
                ParallelEpsilon,
                target.HalfWidth,
                includeOrigin: true);

            if (distance is null || (nearest is not null && distance >= nearest.Value.Distance))
            {
                continue;
            }

            nearest = new AxisHit(distance.Value, target);
        }

        return nearest;
    }
}
