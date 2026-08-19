using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;
using CandidateSet = System.Collections.Generic.SortedSet<(double AlongGap, double PerpGap, double LengthKey, int LeftId, int RightId)>;

namespace AutoDimensionModule.Services;

internal static class RoomLineMerger
{
    private readonly record struct CandidateLines(int LeftId, RoomLine Left, int RightId, RoomLine Right);

    private static readonly double _parallelTolerance = Math.Sin(RoomLineMergeOrdering.BucketDegrees * Math.PI / 180.0);
    private static readonly double _parallelOffsetFt = UnitManager.MmToFoot(DimensionThresholds.FinishBoundaryMergeMm);
    private static readonly double _cornerJoinMaxFt = UnitManager.MmToFoot(DimensionThresholds.CornerJoinMaxMm);
    private static readonly double _collinearGapFt = UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);
    private static readonly double _roomHoleCollinearGapFt = UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm * DimensionThresholds.RoomHoleMergeGapFactor);
    private static readonly double _invisibleMergePerpFt = UnitManager.MmToFoot(DimensionThresholds.InvisibleMergePerpMm);

    private static double ResolveCollinearGapFt(RoomLine left, RoomLine right) =>
        left.Weight == BoundaryWeight.RoomHole || right.Weight == BoundaryWeight.RoomHole
            ? _roomHoleCollinearGapFt
            : _collinearGapFt;

    public static List<RoomLine> MergeInsideRoom(IReadOnlyList<RoomLine> roomLines, IReadOnlyList<TopologyPoint> priorCorners, DimLog log)
    {
        if (!IsSmallRoom(roomLines))
        {
            return CloseVisibleAndAppendInvisible(MergeNearest(roomLines, preferShort: true, log), priorCorners, log);
        }

        (List<RoomLine> visibleLines, List<RoomLine> invisibleLines) = SeparateInvisible(roomLines);
        List<RoomLine> localMerged = ClosePerpendicularCorners(
            MergeNearest(visibleLines, preferShort: true, log), priorCorners, log);
        localMerged.AddRange(invisibleLines);
        return localMerged;
    }

    // Общий greedy merge всех линий после отсева Invisible: те же пороги, что у шага 3.
    // Room.Id не смотрим — пара из одной комнаты и из разных равноправны. Угол Г — по всему набору.
    public static List<RoomLine> MergeLines(IReadOnlyList<RoomLine> lines, DimLog log) =>
        ClosePerpendicularCorners(MergeNearest(lines, preferShort: true, log), priorCorners: [], log);

    // После коллинеарного merge: перпендикулярные линии дотягиваются до пересечения
    // (угол Г), если hit у конца или за концом (в пределах CornerJoinMaxMm) хотя бы одной из них.
    // Т-стык — hit строго ВНУТРИ along-интервала обеих линий — не закрывается. Короткие линии
    // участвуют наравне с длинными. Короткий торец у закрытого угла снимается. Встречные
    // параллельные не трогаем. Шаг 3 — внутри комнаты; шаг 6 (`MergeLines`) — по всем линиям.
    private static List<RoomLine> ClosePerpendicularCorners(IReadOnlyList<RoomLine> lines, IReadOnlyList<TopologyPoint> priorCorners, DimLog log)
    {
        if (lines.Count < 2)
        {
            return [.. lines];
        }

        double[] alongMin = new double[lines.Count];
        double[] alongMax = new double[lines.Count];
        for (int i = 0; i < lines.Count; i++)
        {
            alongMin[i] = lines[i].AlongMin;
            alongMax[i] = lines[i].AlongMax;
        }

        // Углы, закрытые на стадии 02 (RoomFinishGapCloser), тоже участвуют в снятии торцов:
        // пара, сведённая на 02, на 03 даёт gap == 0 и не детектируется как угол.
        var corners = new List<TopologyPoint>(priorCorners);
        for (int i = 0; i < lines.Count; i++)
        {
            for (int j = i + 1; j < lines.Count; j++)
            {
                var left = new RoomLineCornerJoin.AxisSpan(
                    lines[i].Direction, lines[i].Perpendicular, alongMin[i], alongMax[i], lines[i].PerpOffset);
                var right = new RoomLineCornerJoin.AxisSpan(
                    lines[j].Direction, lines[j].Perpendicular, alongMin[j], alongMax[j], lines[j].PerpOffset);

                if (!RoomLineCornerJoin.TryExtendToCorner(
                    left, right, _cornerJoinMaxFt, _parallelTolerance,
                    out RoomLineCornerJoin.AxisSpan joinedLeft,
                    out RoomLineCornerJoin.AxisSpan joinedRight,
                    out TopologyPoint corner))
                {
                    continue;
                }

                CountCornerExtension(alongMin[i], alongMax[i], joinedLeft, log);
                CountCornerExtension(alongMin[j], alongMax[j], joinedRight, log);
                alongMin[i] = joinedLeft.AlongMin;
                alongMax[i] = joinedLeft.AlongMax;
                alongMin[j] = joinedRight.AlongMin;
                alongMax[j] = joinedRight.AlongMax;
                corners.Add(corner);
            }
        }

        var result = new List<RoomLine>(lines.Count);
        for (int i = 0; i < lines.Count; i++)
        {
            RoomLine line = lines[i];
            if (alongMax[i] - alongMin[i] <= _parallelOffsetFt && IsStubAtClosedCorner(line, corners))
            {
                log.CornerStubDropped();
                continue;
            }

            result.Add(line with { AlongMin = alongMin[i], AlongMax = alongMax[i] });
        }

        return result;
    }

    private static void CountCornerExtension(
        double beforeMin,
        double beforeMax,
        RoomLineCornerJoin.AxisSpan after,
        DimLog log)
    {
        const double alongEpsilon = 1e-9;
        if (after.AlongMin < beforeMin - alongEpsilon)
        {
            log.CornerExtended();
        }

        if (after.AlongMax > beforeMax + alongEpsilon)
        {
            log.CornerExtended();
        }
    }

    private static bool IsStubAtClosedCorner(RoomLine line, List<TopologyPoint> corners)
    {
        TopologyPoint mid = RoomLineCornerJoin.PointAt(
            new RoomLineCornerJoin.AxisSpan(
                line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset),
            (line.AlongMin + line.AlongMax) / 2.0);

        foreach (TopologyPoint corner in corners)
        {
            if (RoomLineCornerJoin.IsNearCorner(mid, corner, _parallelOffsetFt))
            {
                return true;
            }
        }

        return false;
    }

    private static List<RoomLine> MergeNearest(IReadOnlyList<RoomLine> rawLines, bool preferShort, DimLog log)
    {
        if (rawLines.Count == 0)
        {
            return [];
        }

        var active = new Dictionary<int, RoomLine>(rawLines.Count);
        var bucketById = new Dictionary<int, int>(rawLines.Count);
        var idsByBucket = new Dictionary<int, HashSet<int>>();
        for (int index = 0; index < rawLines.Count; index++)
        {
            RoomLine line = rawLines[index];
            int bucket = RoomLineMergeOrdering.DirectionBucketIndex(line.Direction);
            active[index] = line;
            bucketById[index] = bucket;
            AddToBucket(idsByBucket, bucket, index);
        }

        var candidates = new CandidateSet();
        void SeedNeighborCandidates(int lineId, bool onlyGreaterIds)
        {
            (int Prev, int Self, int Next) = RoomLineMergeOrdering.NeighborBuckets(bucketById[lineId]);
            for (int neighborIndex = 0; neighborIndex < 3; neighborIndex++)
            {
                int bucket = neighborIndex switch
                {
                    0 => Prev,
                    1 => Self,
                    _ => Next,
                };

                if (!idsByBucket.TryGetValue(bucket, out HashSet<int>? bucketIds))
                {
                    continue;
                }

                foreach (int otherId in bucketIds)
                {
                    if (otherId != lineId && (!onlyGreaterIds || otherId > lineId))
                    {
                        var pair = new CandidateLines(lineId, active[lineId], otherId, active[otherId]);
                        AddCandidate(candidates, pair, preferShort);
                    }
                }
            }
        }

        for (int leftId = 0; leftId < rawLines.Count; leftId++)
        {
            SeedNeighborCandidates(leftId, onlyGreaterIds: true);
        }

        int nextId = rawLines.Count;

        while (candidates.Count > 0)
        {
            (double AlongGap, double PerpGap, double LengthKey, int LeftId, int RightId) candidate = candidates.Min;
            _ = candidates.Remove(candidate);

            if (!active.TryGetValue(candidate.LeftId, out RoomLine? left)
                || !active.TryGetValue(candidate.RightId, out RoomLine? right))
            {
                continue;
            }

            _ = active.Remove(candidate.LeftId);
            _ = active.Remove(candidate.RightId);
            int leftBucket = bucketById[candidate.LeftId];
            int rightBucket = bucketById[candidate.RightId];
            _ = bucketById.Remove(candidate.LeftId);
            _ = bucketById.Remove(candidate.RightId);
            RemoveFromBucket(idsByBucket, leftBucket, candidate.LeftId);
            RemoveFromBucket(idsByBucket, rightBucket, candidate.RightId);

            RoomLine merged = MergePair(left, right);
            int mergedId = nextId++;
            int mergedBucket = RoomLineMergeOrdering.DirectionBucketIndex(merged.Direction);
            active[mergedId] = merged;
            bucketById[mergedId] = mergedBucket;
            AddToBucket(idsByBucket, mergedBucket, mergedId);

            SeedNeighborCandidates(mergedId, onlyGreaterIds: false);
        }

        return [.. active.Values];
    }

    private static bool IsSmallRoom(IReadOnlyList<RoomLine> lines) =>
        lines.Count > 0
            && UnitManager.FootSqToMeterSq(lines[0].Dominant.Room.Area) < DimensionThresholds.SmallRoomAreaM2;

    private static List<RoomLine> CloseVisibleAndAppendInvisible(IReadOnlyList<RoomLine> lines, IReadOnlyList<TopologyPoint> priorCorners, DimLog log)
    {
        (List<RoomLine> visibleLines, List<RoomLine> invisibleLines) = SeparateInvisible(lines);
        List<RoomLine> closed = ClosePerpendicularCorners(visibleLines, priorCorners, log);
        closed.AddRange(invisibleLines);
        return closed;
    }

    private static (List<RoomLine> Visible, List<RoomLine> Invisible) SeparateInvisible(IReadOnlyList<RoomLine> lines)
    {
        var visible = new List<RoomLine>(lines.Count);
        var invisible = new List<RoomLine>();

        foreach (RoomLine line in lines)
        {
            if (IsEntirelyInvisible(line))
            {
                invisible.Add(line);
            }
            else
            {
                visible.Add(line);
            }
        }

        return (visible, invisible);
    }

    // Вес линии — min по сегментам; Invisible самый низкий приоритет, значит все грани Invisible.
    // Видимость на виде уже свёрнута в вес на шаге 2.5a (Resolve), повторно не проверяется.
    private static bool IsEntirelyInvisible(RoomLine line) =>
        line.Weight == BoundaryWeight.Invisible;

    private static void AddCandidate(CandidateSet candidates, CandidateLines pair, bool preferShort)
    {
        if (!TryGetCandidateDistances(pair.Left, pair.Right, out double alongGap, out double perpGap))
        {
            return;
        }

        double minLen = Math.Min(Length(pair.Left), Length(pair.Right));
        double lengthKey = RoomLineMergeOrdering.LengthKey(minLen, preferShort);
        _ = candidates.Add((alongGap, perpGap, lengthKey, Math.Min(pair.LeftId, pair.RightId), Math.Max(pair.LeftId, pair.RightId)));
    }

    private static void AddToBucket(Dictionary<int, HashSet<int>> idsByBucket, int bucket, int id)
    {
        if (!idsByBucket.TryGetValue(bucket, out HashSet<int>? bucketIds))
        {
            bucketIds = [];
            idsByBucket.Add(bucket, bucketIds);
        }

        _ = bucketIds.Add(id);
    }

    private static void RemoveFromBucket(Dictionary<int, HashSet<int>> idsByBucket, int bucket, int id)
    {
        HashSet<int> bucketIds = idsByBucket[bucket];
        _ = bucketIds.Remove(id);
        if (bucketIds.Count == 0)
        {
            _ = idsByBucket.Remove(bucket);
        }
    }

    private static bool TryGetCandidateDistances(RoomLine left, RoomLine right, out double alongGap, out double perpGap)
    {
        RoomLine frame = left;
        RoomLine item = right;

        if (Length(right) > Length(left))
        {
            frame = right;
            item = left;
        }

        alongGap = 0;
        perpGap = 0;

        if (!SegmentMergePredicate.AreParallel(frame.Direction, item.Direction, _parallelTolerance)
            || frame.Perpendicular.Dot(item.Perpendicular) <= 0)
        {
            return false;
        }

        (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = SegmentMergePredicate.ProjectInto(
            frame.Direction,
            frame.Perpendicular,
            item.Direction,
            item.Perpendicular,
            item.AlongMin,
            item.AlongMax,
            item.PerpOffset);

        perpGap = Math.Abs(frame.PerpOffset - itemPerpOffset);
        alongGap = Math.Max(
            0,
            Math.Max(itemAlongMin - frame.AlongMax, frame.AlongMin - itemAlongMax));

        return IsEntirelyInvisible(left) || IsEntirelyInvisible(right)
            ? perpGap <= _invisibleMergePerpFt
                && alongGap <= ResolveCollinearGapFt(left, right) * DimensionThresholds.InvisibleMergeAlongGapFactor
            : perpGap <= _parallelOffsetFt && alongGap <= ResolveCollinearGapFt(left, right);
    }

    private static RoomLine MergePair(RoomLine left, RoomLine right)
    {
        RoomLine frame = left;
        RoomLine item = right;

        if (Length(right) > Length(left))
        {
            frame = right;
            item = left;
        }

        (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = SegmentMergePredicate.ProjectInto(
            frame.Direction,
            frame.Perpendicular,
            item.Direction,
            item.Perpendicular,
            item.AlongMin,
            item.AlongMax,
            item.PerpOffset);

        double frameWeight = Math.Max(frame.MaterialLength, 1e-9);
        double itemWeight = Math.Max(item.MaterialLength * Math.Abs(item.Direction.Dot(frame.Direction)), 1e-9);
        double perpOffset = ((frame.PerpOffset * frameWeight) + (itemPerpOffset * itemWeight))
            / (frameWeight + itemWeight);

        var segments = new List<RoomBoundarySegment>(frame.Segments.Count + item.Segments.Count);
        segments.AddRange(frame.Segments);
        segments.AddRange(item.Segments);

        return new RoomLine(
            frame.Direction,
            frame.Perpendicular,
            Math.Min(frame.AlongMin, itemAlongMin),
            Math.Max(frame.AlongMax, itemAlongMax),
            perpOffset,
            segments);
    }

    private static double Length(RoomLine line) => line.AlongMax - line.AlongMin;
}

