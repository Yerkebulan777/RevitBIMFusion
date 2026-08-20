using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;
using System.Text;
using CandidateSet = System.Collections.Generic.SortedSet<(double AlongGap, double PerpGap, double LengthKey, int LeftId, int RightId)>;

namespace AutoDimensionModule.Services;

internal static class RoomLineMerger
{
    private readonly record struct CandidateLines(int LeftId, RoomLine Left, int RightId, RoomLine Right);

    private static readonly double _parallelTolerance = Math.Sin(RoomLineMergeOrdering.BucketDegrees * Math.PI / 180.0);
    private static readonly double _collinearGapFt = UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);
    private static readonly double _roomHoleCollinearGapFt = UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm * DimensionThresholds.RoomHoleMergeGapFactor);
    private static readonly double _invisibleMergePerpFt = UnitManager.MmToFoot(DimensionThresholds.InvisibleMergePerpMm);

    private static double ResolveCollinearGapFt(RoomLine left, RoomLine right) =>
        left.Weight == BoundaryWeight.RoomHole || right.Weight == BoundaryWeight.RoomHole
            ? _roomHoleCollinearGapFt
            : _collinearGapFt;

    // Δperp-порог пары — по средней длине двух линий: ступени ResolveMergePerpGapMm
    // (300 / 500 / 1000 мм). Пары с Invisible — плоский порог, без ступеней.
    private static double ResolvePerpGapFt(RoomLine left, RoomLine right) =>
        UnitManager.MmToFoot(
            DimensionThresholds.ResolveMergePerpGapMm(
                UnitManager.FootToMm((Length(left) + Length(right)) / 2.0)));

    // Только коллинеарная склейка: перпендикулярные концы (угол Г) не дотягиваются.
    public static List<RoomLine> MergeInsideRoom(IReadOnlyList<RoomLine> roomLines)
    {
        if (!IsSmallRoom(roomLines))
        {
            return MergeNearest(roomLines, preferShort: true);
        }

        (List<RoomLine> visibleLines, List<RoomLine> invisibleLines) = SeparateInvisible(roomLines);
        List<RoomLine> localMerged = MergeNearest(visibleLines, preferShort: true);
        localMerged.AddRange(invisibleLines);
        return localMerged;
    }

    // Общий greedy merge всех линий после offset: те же пороги, что у шага 3.
    // Room.Id не смотрим — пара из одной комнаты и из разных равноправны.
    public static List<RoomLine> MergeLines(IReadOnlyList<RoomLine> lines, DimLog log) =>
        MergeNearest(lines, preferShort: true, log);

    private static List<RoomLine> MergeNearest(IReadOnlyList<RoomLine> rawLines, bool preferShort, DimLog? log = null)
    {
        if (rawLines.Count == 0)
        {
            log?.Dbg("merge (06): {Merges} pairs{Details}", 0, "");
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

        var merges = log is null ? null : new StringBuilder();
        int mergeCount = 0;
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

            if (merges is not null)
            {
                _ = ClassifyPair(left, right, out double alongGap, out double perpGap, out double alongMax, out double perpMax);
                AppendPairLine(merges, left, right, alongGap, perpGap, alongMax, perpMax, "merge");
                mergeCount++;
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

        if (log is not null)
        {
            var skips = new StringBuilder();
            int skipCount = CollectNearbySkips(active, bucketById, idsByBucket, skips);
            log.Dbg("merge (06): {Merges} pairs{Details}", mergeCount, merges);
            if (skipCount > 0)
            {
                log.Dbg("merge-skip (06): {Near} nearby{Details}", skipCount, skips);
            }
        }

        return [.. active.Values];
    }

    private static bool IsSmallRoom(IReadOnlyList<RoomLine> lines) =>
        lines.Count > 0
            && UnitManager.FootSqToMeterSq(lines[0].Dominant.Room.Area) < DimensionThresholds.SmallRoomAreaM2;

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
        if (ClassifyPair(pair.Left, pair.Right, out double alongGap, out double perpGap, out _, out _) != "merge")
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

    // Допуск пары: параллельность (sin 3°), сонаправленные нормали, Δperp по средней длине,
    // along-gap. Nearby (лог skip) — в пределах 2× геометрического порога средней длины пары.
    // null — не пара; "merge" / "perp" / "along" / "opposite".
    private static string? ClassifyPair(
        RoomLine left,
        RoomLine right,
        out double alongGap,
        out double perpGap,
        out double alongMax,
        out double perpMax)
    {
        alongGap = 0;
        perpGap = 0;
        alongMax = 0;
        perpMax = 0;

        RoomLine frame = left;
        RoomLine item = right;
        if (Length(right) > Length(left))
        {
            frame = right;
            item = left;
        }

        if (!SegmentMergePredicate.AreParallel(frame.Direction, item.Direction, _parallelTolerance))
        {
            return null;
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
        alongGap = Math.Max(0, Math.Max(itemAlongMin - frame.AlongMax, frame.AlongMin - itemAlongMax));

        bool opposite = frame.Perpendicular.Dot(item.Perpendicular) <= 0;
        bool invisible = IsEntirelyInvisible(left) || IsEntirelyInvisible(right);
        alongMax = ResolveCollinearGapFt(left, right)
            * (invisible ? DimensionThresholds.InvisibleMergeAlongGapFactor : 1);
        double geomPerpMax = ResolvePerpGapFt(left, right);
        perpMax = invisible ? _invisibleMergePerpFt : geomPerpMax;

        bool nearby = perpGap <= geomPerpMax * 2
            && alongGap <= ResolveCollinearGapFt(left, right) * 2;
        if (!opposite && perpGap <= perpMax && alongGap <= alongMax)
        {
            return "merge";
        }

        if (!nearby)
        {
            return null;
        }

        if (opposite)
        {
            return "opposite";
        }

        return perpGap > perpMax ? "perp" : "along";
    }

    private static int CollectNearbySkips(
        Dictionary<int, RoomLine> active,
        Dictionary<int, int> bucketById,
        Dictionary<int, HashSet<int>> idsByBucket,
        StringBuilder skips)
    {
        int[] ids = [.. active.Keys];
        Array.Sort(ids);
        int count = 0;

        foreach (int lineId in ids)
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
                    if (otherId <= lineId)
                    {
                        continue;
                    }

                    string? kind = ClassifyPair(
                        active[lineId],
                        active[otherId],
                        out double alongGap,
                        out double perpGap,
                        out double alongMax,
                        out double perpMax);
                    if (kind is null or "merge")
                    {
                        continue;
                    }

                    AppendPairLine(skips, active[lineId], active[otherId], alongGap, perpGap, alongMax, perpMax, kind);
                    count++;
                }
            }
        }

        return count;
    }

    private static void AppendPairLine(
        StringBuilder builder,
        RoomLine left,
        RoomLine right,
        double alongGap,
        double perpGap,
        double alongMax,
        double perpMax,
        string reason)
    {
        if (builder.Length == 0)
        {
            _ = builder.AppendLine();
        }

        _ = builder.Append("  ")
            .Append(FormatLine(left))
            .Append(" + ")
            .Append(FormatLine(right))
            .Append(" Δperp ").Append(Mm(perpGap)).Append('/').Append(Mm(perpMax))
            .Append(" along ").Append(Mm(alongGap)).Append('/').Append(Mm(alongMax))
            .Append(' ').Append(reason)
            .AppendLine();
    }

    private static string FormatLine(RoomLine line) =>
        TopologyXyz.GetRawElementId(line.Dominant.BoundaryElementId)
        + " " + DimLog.FormatRoomNumber(line.Dominant.Room)
        + " " + line.Weight
        + " " + Mm(Length(line)) + "mm";

    private static int Mm(double feet) => (int)UnitManager.FootToWholeMm(feet);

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
