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
        List<RoomLine> groups = MergeNearest(insideRooms, preferShort: false, logger);

        logger?.LogDebug(
            "merge по помещениям и общий: {Raw} линий → {InsideRooms} после помещений → {Groups} групп",
            rawLines.Count,
            insideRooms.Count,
            groups.Count);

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

        var result = new List<RoomLine>(rawLines.Count);
        foreach (ElementId roomId in roomIds)
        {
            List<RoomLine> roomLines = linesByRoom[roomId];
            List<RoomLine> mergedLines = MergeNearest(roomLines, preferShort: true, logger);
            result.AddRange(mergedLines);
        }

        return result;
    }

    private static List<RoomLine> MergeNearest(IReadOnlyList<RoomLine> rawLines, bool preferShort, ILogger? logger)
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
                        AddCandidate(candidates, pair, preferShort, logger);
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

    private static void AddCandidate(CandidateSet candidates, CandidateLines pair, bool preferShort, ILogger? logger)
    {
        if (!TryGetCandidateDistances(
                pair.Left,
                pair.Right,
                logger,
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
        ILogger? logger,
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
            item.PerpOffset);

        perpGap = Math.Abs(frame.PerpOffset - itemPerpOffset);
        alongGap = Math.Max(
            0,
            Math.Max(itemAlongMin - frame.AlongMax, frame.AlongMin - itemAlongMax));

        if (perpGap > ParallelOffsetFt)
        {
            LogMergeReject(
                logger,
                left,
                right,
                frame,
                item,
                itemAlongMin,
                itemAlongMax,
                itemPerpOffset,
                "perp",
                perpGap,
                ParallelOffsetFt,
                alongGap,
                ResolveCollinearGapFt(left, right));
            return false;
        }

        double alongGapThresholdFt = ResolveCollinearGapFt(left, right);

        if (alongGap > alongGapThresholdFt)
        {
            LogMergeReject(
                logger,
                left,
                right,
                frame,
                item,
                itemAlongMin,
                itemAlongMax,
                itemPerpOffset,
                "along",
                perpGap,
                ParallelOffsetFt,
                alongGap,
                alongGapThresholdFt);
            return false;
        }

        return true;
    }

    // Только после параллельности и сонаправленных нормалей: иначе шум от встречных сторон комнаты.
    // along/perp item — уже в базисе frame (после ProjectInto); gap = пустой участок между этими интервалами.
    private static void LogMergeReject(
        ILogger? logger,
        RoomLine left,
        RoomLine right,
        RoomLine frame,
        RoomLine item,
        double itemAlongMinFt,
        double itemAlongMaxFt,
        double itemPerpOffsetFt,
        string reason,
        double perpGapFt,
        double perpThresholdFt,
        double alongGapFt,
        double alongThresholdFt)
    {
        logger?.LogDebug(
            "merge-reject: {Left}/{Right} {Reason} Δperp={PerpMm}/{ThrMm} gap={AlongMm}/{GapThrMm} room={Room} frame={FrameId}:{FrameWeight} along={FrameAlongMin}..{FrameAlongMax} perp={FramePerp} len={FrameLen} segs=[{FrameSegs}] item={ItemId}:{ItemWeight} along={ItemAlongMin}..{ItemAlongMax} perp={ItemPerp} len={ItemLen} segs=[{ItemSegs}]",
            left.Dominant.BoundaryElementId,
            right.Dominant.BoundaryElementId,
            reason,
            UnitManager.FootToWholeMm(perpGapFt),
            UnitManager.FootToWholeMm(perpThresholdFt),
            UnitManager.FootToWholeMm(alongGapFt),
            UnitManager.FootToWholeMm(alongThresholdFt),
            left.Dominant.Room.Id,
            frame.Dominant.BoundaryElementId,
            frame.Weight,
            UnitManager.FootToWholeMm(frame.AlongMin),
            UnitManager.FootToWholeMm(frame.AlongMax),
            UnitManager.FootToWholeMm(frame.PerpOffset),
            UnitManager.FootToWholeMm(Length(frame)),
            FormatSegments(frame.Segments),
            item.Dominant.BoundaryElementId,
            item.Weight,
            UnitManager.FootToWholeMm(itemAlongMinFt),
            UnitManager.FootToWholeMm(itemAlongMaxFt),
            UnitManager.FootToWholeMm(itemPerpOffsetFt),
            UnitManager.FootToWholeMm(itemAlongMaxFt - itemAlongMinFt),
            FormatSegments(item.Segments));
    }

    private static string FormatSegments(IReadOnlyList<RoomBoundarySegment> segments)
    {
        if (segments.Count == 0)
        {
            return string.Empty;
        }

        var text = new StringBuilder();
        for (int index = 0; index < segments.Count; index++)
        {
            if (index > 0)
            {
                _ = text.Append(',');
            }

            RoomBoundarySegment segment = segments[index];
            _ = text.Append(segment.BoundaryElementId);
            _ = text.Append(':');
            _ = text.Append(segment.Weight);
        }

        return text.ToString();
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
