using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineMerger
{
    private readonly record struct CandidateLines(int LeftId, RoomLine Left, int RightId, RoomLine Right);

    private static readonly double ParallelTolerance = Math.Sin(3.0 * Math.PI / 180.0);
    private static readonly double ParallelOffsetFt = UnitManager.MmToFoot(DimensionThresholds.FinishBoundaryMergeMm);
    private static readonly double OverlapParallelOffsetFt = UnitManager.MmToFoot(DimensionThresholds.FinishBoundaryMergeOverlapPerpMm);
    private static readonly double CollinearGapFt = UnitManager.MmToFoot(DimensionThresholds.FinishBoundaryMergeGapMm);

    public static List<RoomLine> MergeOffsetLines(IReadOnlyList<RoomLine> rawLines, ILogger? logger = null)
    {
        List<RoomLine> insideRooms = MergeInsideRooms(rawLines);
        List<RoomLine> groups = MergeNearest(insideRooms, preferShort: false);

        logger?.LogDebug(
            "merge по помещениям и общий: {Raw} офсетнутых линий → {InsideRooms} после помещений → {Groups} групп",
            rawLines.Count,
            insideRooms.Count,
            groups.Count);

        return groups;
    }

    private static List<RoomLine> MergeInsideRooms(IReadOnlyList<RoomLine> rawLines)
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

        var result = new List<RoomLine>(rawLines.Count);
        foreach (ElementId roomId in roomIds)
        {
            List<RoomLine> roomLines = linesByRoom[roomId];
            List<RoomLine> mergedLines = MergeNearest(roomLines, preferShort: true);
            result.AddRange(mergedLines);
        }

        return result;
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

        var candidates = new SortedSet<(double AlongGap, double PerpGap, double LengthKey, int LeftId, int RightId)>();
        for (int leftId = 0; leftId < rawLines.Count; leftId++)
        {
            (int Prev, int Self, int Next) neighborBuckets = RoomLineMergeOrdering.NeighborBuckets(bucketById[leftId]);
            for (int neighborIndex = 0; neighborIndex < 3; neighborIndex++)
            {
                int bucket = neighborIndex switch
                {
                    0 => neighborBuckets.Prev,
                    1 => neighborBuckets.Self,
                    _ => neighborBuckets.Next,
                };

                if (!idsByBucket.TryGetValue(bucket, out HashSet<int>? bucketIds))
                {
                    continue;
                }

                foreach (int rightId in bucketIds)
                {
                    if (rightId > leftId)
                    {
                        AddCandidate(candidates, new CandidateLines(leftId, active[leftId], rightId, active[rightId]), preferShort);
                    }
                }
            }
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

            (int Prev, int Self, int Next) neighborBuckets = RoomLineMergeOrdering.NeighborBuckets(mergedBucket);
            for (int neighborIndex = 0; neighborIndex < 3; neighborIndex++)
            {
                int bucket = neighborIndex switch
                {
                    0 => neighborBuckets.Prev,
                    1 => neighborBuckets.Self,
                    _ => neighborBuckets.Next,
                };

                if (!idsByBucket.TryGetValue(bucket, out HashSet<int>? bucketIds))
                {
                    continue;
                }

                foreach (int otherId in bucketIds)
                {
                    if (otherId != mergedId)
                    {
                        AddCandidate(candidates, new CandidateLines(mergedId, merged, otherId, active[otherId]), preferShort);
                    }
                }
            }
        }

        var result = new List<RoomLine>(active.Count);
        foreach (RoomLine line in active.Values)
        {
            result.Add(line);
        }

        return result;
    }

    private static void AddCandidate(SortedSet<(double AlongGap, double PerpGap, double LengthKey, int LeftId, int RightId)> candidates, CandidateLines pair, bool preferShort)
    {
        if (!TryGetCandidateDistances(
                pair.Left,
                pair.Right,
                out double alongGap,
                out double perpGap))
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

    private static bool TryGetCandidateDistances(
        RoomLine left,
        RoomLine right,
        out double alongGap,
        out double perpGap)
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
            item.MergePerpOffset);

        bool overlapping = frame.AlongMin <= itemAlongMax && itemAlongMin <= frame.AlongMax;
        double perpThreshold = overlapping ? OverlapParallelOffsetFt : ParallelOffsetFt;
        perpGap = Math.Abs(frame.MergePerpOffset - itemPerpOffset);

        if (perpGap > perpThreshold)
        {
            return false;
        }

        alongGap = overlapping
            ? 0
            : Math.Max(itemAlongMin - frame.AlongMax, frame.AlongMin - itemAlongMax);

        return alongGap <= CollinearGapFt;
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

        (double itemAlongMin, double itemAlongMax, _) = SegmentMergePredicate.ProjectInto(
            frame.Direction,
            frame.Perpendicular,
            item.Direction,
            item.Perpendicular,
            item.AlongMin,
            item.AlongMax,
            item.MergePerpOffset);

        (_, _, double itemDrawPerpOffset) = SegmentMergePredicate.ProjectInto(
            frame.Direction,
            frame.Perpendicular,
            item.Direction,
            item.Perpendicular,
            item.AlongMin,
            item.AlongMax,
            item.PerpOffset);

        double frameWeight = Math.Max(frame.MaterialLength, 1e-9);
        double itemWeight = Math.Max(item.MaterialLength * Math.Abs(item.Direction.Dot(frame.Direction)), 1e-9);
        double drawPerpOffset = ((frame.PerpOffset * frameWeight) + (itemDrawPerpOffset * itemWeight))
            / (frameWeight + itemWeight);

        var segments = new List<RoomBoundarySegment>(frame.Segments.Count + item.Segments.Count);
        segments.AddRange(frame.Segments);
        segments.AddRange(item.Segments);

        var merged = new RoomLine(
            frame.Direction,
            frame.Perpendicular,
            Math.Min(frame.AlongMin, itemAlongMin),
            Math.Max(frame.AlongMax, itemAlongMax),
            drawPerpOffset,
            segments);

        return merged with { MergePerpOffset = ResolveMergePerpOffset(merged) };
    }

    private static double ResolveMergePerpOffset(RoomLine line)
    {
        double mergedLengthMm = UnitManager.FootToWholeMm(Length(line));
        double roomAreaM2 = UnitManager.FootSqToMeterSq(line.Dominant.Room.Area);
        XYZ finishMid = line.Dominant.Segment.Evaluate(0.5, true);

        return RoomOffsetLineBuilder.ResolveOffsetPerpCoord(
            finishMid,
            TopologyXyz.ToXyz(line.Perpendicular),
            roomAreaM2,
            mergedLengthMm).PerpOffset;
    }

    private static double Length(RoomLine line) => line.AlongMax - line.AlongMin;
}
