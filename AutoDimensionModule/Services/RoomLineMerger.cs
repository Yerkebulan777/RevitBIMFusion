using System.Text;
using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using CandidateSet = System.Collections.Generic.SortedSet<(double AlongGap, double PerpGap, double LengthKey, int LeftId, int RightId)>;

namespace AutoDimensionModule.Services;

internal static class RoomLineMerger
{
    private readonly record struct CandidateLines(int LeftId, RoomLine Left, int RightId, RoomLine Right);

    private static readonly double ParallelTolerance =
        Math.Sin(RoomLineMergeOrdering.BucketDegrees * Math.PI / 180.0);
    private static readonly double ParallelOffsetFt = UnitManager.MmToFoot(DimensionThresholds.FinishBoundaryMergeMm);
    private static readonly double CollinearGapFt = UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);
    private static readonly double RoomHoleCollinearGapFt =
        UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm * DimensionThresholds.RoomHoleMergeGapFactor);

    private static double ResolveCollinearGapFt(RoomLine left, RoomLine right) =>
        left.Weight == BoundaryWeight.RoomHole || right.Weight == BoundaryWeight.RoomHole
            ? RoomHoleCollinearGapFt
            : CollinearGapFt;

    // Двухэтапный greedy merge finish-линий (до табличного offset).
    public static List<RoomLine> MergeLines(IReadOnlyList<RoomLine> rawLines, ILogger? logger = null)
    {
        List<RoomLine> insideRooms = MergeInsideRooms(rawLines, logger);
        List<RoomLine> groups = MergeNearest(insideRooms, preferShort: false);

        logger?.LogDebug(
            "merge по помещениям и общий: {Raw} линий → {InsideRooms} после помещений → {Groups} групп",
            rawLines.Count,
            insideRooms.Count,
            groups.Count);

        var groupLines = new StringBuilder();
        foreach (RoomLine line in groups)
        {
            RoomLineLog.Append(groupLines, line);
        }

        if (groupLines.Length > 0)
        {
            logger?.LogDebug("room-group:\n{Lines}", groupLines);
        }

        return groups;
    }

    private static List<RoomLine> MergeInsideRooms(IReadOnlyList<RoomLine> rawLines, ILogger? logger)
    {
        var linesByRoom = new Dictionary<ElementId, List<RoomLine>>();
        var roomIds = new List<ElementId>();

        foreach (RoomLine line in rawLines)
        {
            ElementId roomId = line.Dominant.Room.Id;
            if (!linesByRoom.TryGetValue(roomId, out List<RoomLine>? roomLines))
            {
                roomLines = [];
                linesByRoom.Add(roomId, roomLines);
                roomIds.Add(roomId);
            }

            roomLines.Add(line);
        }

        var extensions = new StringBuilder();
        int extendedEnds = 0;
        int droppedStubs = 0;
        var result = new List<RoomLine>(rawLines.Count);
        foreach (ElementId roomId in roomIds)
        {
            List<RoomLine> roomLines = linesByRoom[roomId];
            List<RoomLine> mergedLines = MergeNearest(roomLines, preferShort: true);
            result.AddRange(ClosePerpendicularCorners(mergedLines, extensions, ref extendedEnds, ref droppedStubs));
        }

        logger?.LogDebug(
            "room-угол: дотянуто концов {Hits}, снято торцов {Stubs}",
            extendedEnds,
            droppedStubs);
        if (extensions.Length > 0)
        {
            logger?.LogDebug("room-угол:\n{Lines}", extensions);
        }

        return result;
    }

    // После коллинеарного merge комнаты: две длинные стены буквы Г дотягиваются до пересечения
    // (оба конца не дальше FinishBoundaryMergeMm и оба не доходят до hit). Короткий торец у этого
    // угла снимается. Т-стык (hit внутри along-интервала партнёра) не закрываем — иначе короткая
    // линия уезжает в пустой зазор длинной merge-группы. Встречные параллельные не трогаем.
    private static List<RoomLine> ClosePerpendicularCorners(
        IReadOnlyList<RoomLine> lines,
        StringBuilder extensions,
        ref int extendedEnds,
        ref int droppedStubs)
    {
        if (lines.Count < 2)
        {
            return [.. lines];
        }

        var alongMin = new double[lines.Count];
        var alongMax = new double[lines.Count];
        for (int i = 0; i < lines.Count; i++)
        {
            alongMin[i] = lines[i].AlongMin;
            alongMax[i] = lines[i].AlongMax;
        }

        var corners = new List<TopologyPoint>();
        for (int i = 0; i < lines.Count; i++)
        {
            if (alongMax[i] - alongMin[i] <= ParallelOffsetFt)
            {
                continue;
            }

            for (int j = i + 1; j < lines.Count; j++)
            {
                if (alongMax[j] - alongMin[j] <= ParallelOffsetFt)
                {
                    continue;
                }

                var left = new RoomLineCornerJoin.AxisSpan(
                    lines[i].Direction, lines[i].Perpendicular, alongMin[i], alongMax[i], lines[i].PerpOffset);
                var right = new RoomLineCornerJoin.AxisSpan(
                    lines[j].Direction, lines[j].Perpendicular, alongMin[j], alongMax[j], lines[j].PerpOffset);

                if (!RoomLineCornerJoin.TryExtendToCorner(
                    left, right, ParallelOffsetFt, ParallelTolerance,
                    out RoomLineCornerJoin.AxisSpan joinedLeft,
                    out RoomLineCornerJoin.AxisSpan joinedRight,
                    out TopologyPoint corner))
                {
                    continue;
                }

                AppendCornerExtension(
                    extensions, lines[i], alongMin[i], alongMax[i], joinedLeft,
                    lines[j], alongMin[j], alongMax[j], ref extendedEnds);
                AppendCornerExtension(
                    extensions, lines[j], alongMin[j], alongMax[j], joinedRight,
                    lines[i], alongMin[i], alongMax[i], ref extendedEnds);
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
            if (alongMax[i] - alongMin[i] <= ParallelOffsetFt && IsStubAtClosedCorner(line, corners))
            {
                droppedStubs++;
                RoomLineLog.Append(extensions, line, "stub");
                continue;
            }

            result.Add(line with { AlongMin = alongMin[i], AlongMax = alongMax[i] });
        }

        return result;
    }

    private static void AppendCornerExtension(
        StringBuilder lines,
        RoomLine line,
        double beforeMin,
        double beforeMax,
        RoomLineCornerJoin.AxisSpan after,
        RoomLine partner,
        double partnerMin,
        double partnerMax,
        ref int extendedEnds)
    {
        const double alongEpsilon = 1e-9;
        if (after.AlongMin < beforeMin - alongEpsilon)
        {
            extendedEnds++;
        }

        if (after.AlongMax > beforeMax + alongEpsilon)
        {
            extendedEnds++;
        }

        double beforeMm = UnitManager.FootToWholeMm(beforeMax - beforeMin);
        double afterMm = UnitManager.FootToWholeMm(after.AlongMax - after.AlongMin);
        if (afterMm <= beforeMm)
        {
            return;
        }

        _ = lines.Append('+').Append(afterMm - beforeMm).Append(" mm weight=").Append(line.Weight);
        _ = lines.Append(" lenMm=").Append(beforeMm).Append('→').Append(afterMm);
        _ = lines.Append(" rooms=[").Append(RoomLineLog.Rooms(line.Rooms)).Append(']');
        _ = lines.Append(" segs=[").Append(RoomLineLog.Segments(line.Segments)).Append(']');
        _ = lines.Append(" with lenMm=").Append(UnitManager.FootToWholeMm(partnerMax - partnerMin));
        _ = lines.Append(" segs=[").Append(RoomLineLog.Segments(partner.Segments)).Append("]\n");
    }

    private static bool IsStubAtClosedCorner(RoomLine line, List<TopologyPoint> corners)
    {
        TopologyPoint mid = RoomLineCornerJoin.PointAt(
            new RoomLineCornerJoin.AxisSpan(
                line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset),
            (line.AlongMin + line.AlongMax) / 2.0);

        foreach (TopologyPoint corner in corners)
        {
            if (RoomLineCornerJoin.IsNearCorner(mid, corner, ParallelOffsetFt))
            {
                return true;
            }
        }

        return false;
    }

    private static List<RoomLine> MergeNearest(IReadOnlyList<RoomLine> rawLines, bool preferShort)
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

        var result = new List<RoomLine>(active.Count);
        foreach (RoomLine line in active.Values)
        {
            result.Add(line);
        }

        return result;
    }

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

        if (!SegmentMergePredicate.AreParallel(frame.Direction, item.Direction, ParallelTolerance)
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

        return perpGap <= ParallelOffsetFt && alongGap <= ResolveCollinearGapFt(left, right);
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
