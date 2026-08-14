using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.Text;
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

    public static List<RoomLine> MergeInsideRoom(
        IReadOnlyList<RoomLine> roomLines,
        ref int extendedEnds,
        ref int droppedStubs,
        StringBuilder? droppedInvisibleIds,
        ref int droppedInvisible)
    {
        IReadOnlyList<RoomLine> toMerge = IsSmallRoom(roomLines)
            ? DropEntirelyInvisible(roomLines, droppedInvisibleIds, ref droppedInvisible)
            : roomLines;
        List<RoomLine> merged = MergeNearest(
            toMerge, preferShort: true, droppedInvisibleIds, ref droppedInvisible);
        return ClosePerpendicularCorners(merged, ref extendedEnds, ref droppedStubs);
    }

    // 3.2 — общий merge: коллинеарный MergeNearest (preferLong), затем закрытие перпендикулярных
    // углов Г по всем линиям (межкомнатные углы — per-room замыкание 3.1 их не видит). Счётчики
    // CornerHits/CornerStubs накапливаются в те же поля, что и per-room, — один лог room-corners:.
    public static List<RoomLine> MergeLines(
        IReadOnlyList<RoomLine> insideRoomLines,
        ref int extendedEnds,
        ref int droppedStubs,
        ILogger? logger = null)
    {
        int droppedInvisible = 0;
        List<RoomLine> groups = MergeNearest(
            insideRoomLines, preferShort: false, droppedInvisibleIds: null, ref droppedInvisible);
        DiagnoseSingles(insideRoomLines, groups, logger);
        List<RoomLine> closed = ClosePerpendicularCorners(groups, ref extendedEnds, ref droppedStubs, logger, logOpenEnds: true);

        logger?.LogDebug(
            "merge: {InsideRooms} after local merge → {Groups} after cross-room merge",
            insideRoomLines.Count,
            closed.Count);

        return closed;
    }

    // Диагностика линий, оставшихся без коллинеарного партнёра после MergeNearest: какие не слились и
    // почему. Линия «одиночка», если её доминирующий ElementId не встречается ни в одной смерженной
    // группе (merge поглощает Segments участников — у одиночки Segments из одной исходной грани).
    // Причина — по ближайшему коллинеарному соседу: counter-parallel / perp-gap / along-gap / no-neighbor.
    private static void DiagnoseSingles(
        IReadOnlyList<RoomLine> rawLines,
        IReadOnlyList<RoomLine> merged,
        ILogger? logger)
    {
        if (logger is null || rawLines.Count == 0)
        {
            return;
        }

        // Группы поглощают Segments участников, поэтому сравнение по доминирующему ElementId одиночки
        // с наличием его в какой-то группе — быстрая предварительная проверка; WasAbsorbed уточняет по
        // along-интервалу (один ElementId может делиться несколькими гранями).
        var mergedElementIds = new HashSet<ElementId>();
        foreach (RoomLine group in merged)
        {
            foreach (RoomBoundarySegment segment in group.Segments)
            {
                _ = mergedElementIds.Add(segment.BoundaryElementId);
            }
        }

        var alongGapIds = new StringBuilder();
        var perpGapIds = new StringBuilder();
        var counterIds = new StringBuilder();
        var noNeighborIds = new StringBuilder();
        int absorbed = 0;

        foreach (RoomLine line in rawLines)
        {
            ElementId id = line.Segments[0].BoundaryElementId;
            if (mergedElementIds.Contains(id) && WasAbsorbed(line, merged))
            {
                absorbed++;
                continue;
            }

            switch (ClassifySingleReason(line, rawLines))
            {
                case SingleReason.AlongGap:
                    RoomLineLog.AppendLineIds(alongGapIds, line);
                    break;
                case SingleReason.PerpGap:
                    RoomLineLog.AppendLineIds(perpGapIds, line);
                    break;
                case SingleReason.CounterParallel:
                    RoomLineLog.AppendLineIds(counterIds, line);
                    break;
                default:
                    RoomLineLog.AppendLineIds(noNeighborIds, line);
                    break;
            }
        }

        int total = CountTokens(alongGapIds) + CountTokens(perpGapIds)
            + CountTokens(counterIds) + CountTokens(noNeighborIds);

        // Всегда пишем сводку (даже при 0 одиночек) — подтверждает, что диагностика отработала,
        // и показывает баланс raw / absorbed / singles.
        logger.LogDebug(
            "merge-singles: raw {Raw}, absorbed {Absorbed}, singles {Total}",
            rawLines.Count,
            absorbed,
            total);

        if (total == 0)
        {
            return;
        }

        var parts = new List<string>(4);
        AppendCategory(parts, "along-gap", alongGapIds);
        AppendCategory(parts, "perp-gap", perpGapIds);
        AppendCategory(parts, "counter", counterIds);
        AppendCategory(parts, "no-neighbor", noNeighborIds);

        logger.LogDebug(
            "merge-singles {Total}: {Parts}",
            total,
            string.Join(", ", parts));
    }

    // ElementId одиночки присутствует в какой-то группе, но это ещё не значит, что именно эта линия
    // слилась: ElementId может делиться несколькими гранями. Доп. проверка — along-интервал одиночки
    // покрыт интервалом какой-то группы того же направления (бакет k±1).
    private static bool WasAbsorbed(RoomLine single, IReadOnlyList<RoomLine> merged)
    {
        int bucket = RoomLineMergeOrdering.DirectionBucketIndex(single.Direction);

        foreach (RoomLine group in merged)
        {
            int groupBucket = RoomLineMergeOrdering.DirectionBucketIndex(group.Direction);
            (int prev, int self, int next) = RoomLineMergeOrdering.NeighborBuckets(bucket);
            if (groupBucket != prev && groupBucket != self && groupBucket != next)
            {
                continue;
            }

            (double itemAlongMin, double itemAlongMax, _) = SegmentMergePredicate.ProjectInto(
                group.Direction, group.Perpendicular,
                single.Direction, single.Perpendicular,
                single.AlongMin, single.AlongMax, single.PerpOffset);

            if (itemAlongMin >= group.AlongMin && itemAlongMax <= group.AlongMax)
            {
                return true;
            }
        }

        return false;
    }

    private enum SingleReason { NoNeighbor, CounterParallel, PerpGap, AlongGap }

    // Ближайший коллинеарный сосед (бакет k±1): если сонаправленность нормалей нарушена — counter;
    // иначе Δperp и along-gap в базисе более длинного решают, какой порог превышен.
    private static SingleReason ClassifySingleReason(RoomLine line, IReadOnlyList<RoomLine> allLines)
    {
        int bucket = RoomLineMergeOrdering.DirectionBucketIndex(line.Direction);
        (int prev, int self, int next) = RoomLineMergeOrdering.NeighborBuckets(bucket);

        SingleReason reason = SingleReason.NoNeighbor;
        double bestScore = double.PositiveInfinity;

        foreach (RoomLine other in allLines)
        {
            if (ReferenceEquals(other, line))
            {
                continue;
            }

            int otherBucket = RoomLineMergeOrdering.DirectionBucketIndex(other.Direction);
            if (otherBucket != prev && otherBucket != self && otherBucket != next)
            {
                continue;
            }

            if (!SegmentMergePredicate.AreParallel(line.Direction, other.Direction, _parallelTolerance))
            {
                continue;
            }

            RoomLine frame = Length(line) >= Length(other) ? line : other;
            RoomLine item = frame == line ? other : line;

            if (frame.Perpendicular.Dot(item.Perpendicular) <= 0)
            {
                // Встречные нормали — сразу контр-причина, но ищем дальше, есть ли сонаправленный.
                if (reason == SingleReason.NoNeighbor)
                {
                    reason = SingleReason.CounterParallel;
                }
                continue;
            }

            (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = SegmentMergePredicate.ProjectInto(
                frame.Direction, frame.Perpendicular,
                item.Direction, item.Perpendicular,
                item.AlongMin, item.AlongMax, item.PerpOffset);

            double perpGap = Math.Abs(frame.PerpOffset - itemPerpOffset);
            double alongGap = Math.Max(0, Math.Max(itemAlongMin - frame.AlongMax, frame.AlongMin - itemAlongMax));
            double score = perpGap + alongGap;

            if (score >= bestScore)
            {
                continue;
            }

            bestScore = score;

            // Пара в допуске merge (perpGap ≤ 300 мм и alongGap ≤ CollinearGapMm) должна была слиться —
            // это не причина одиночки. Коллинеарные с разрывом < 300 мм не трогаем в диагностике:
            // они сольются на merge и так. Причину назначаем только при реальном превышении порога.
            if (perpGap > _parallelOffsetFt)
            {
                reason = SingleReason.PerpGap;
            }
            else if (alongGap > ResolveCollinearGapFt(line, other))
            {
                reason = SingleReason.AlongGap;
            }
            // иначе — пара в допуске, пропускаем: оставляем ранее найденную причину (или NoNeighbor).
        }

        return reason;
    }

    private static int CountTokens(StringBuilder ids) =>
        ids.Length == 0 ? 0 : ids.ToString().Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries).Length;

    private static void AppendCategory(List<string> parts, string label, StringBuilder ids)
    {
        if (ids.Length == 0)
        {
            return;
        }

        parts.Add($"{label} {CountTokens(ids)} [{ids}]");
    }

    // После коллинеарного merge: перпендикулярные линии дотягиваются до пересечения (угол Г), если
    // hit у конца или за концом (в пределах CornerJoinMaxMm) хотя бы одной из них. Т-стык —
    // hit строго ВНУТРИ along-интервала обеих линий — не закрывается. Короткие линии участвуют
    // наравне с длинными. Короткий торец у закрытого угла снимается. Встречные параллельные не трогаем.
    private static List<RoomLine> ClosePerpendicularCorners(
        IReadOnlyList<RoomLine> lines,
        ref int extendedEnds,
        ref int droppedStubs,
        ILogger? logger = null,
        bool logOpenEnds = false)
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

        var corners = new List<TopologyPoint>();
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

                CountCornerExtension(alongMin[i], alongMax[i], joinedLeft, ref extendedEnds);
                CountCornerExtension(alongMin[j], alongMax[j], joinedRight, ref extendedEnds);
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
                droppedStubs++;
                continue;
            }

            result.Add(line with { AlongMin = alongMin[i], AlongMax = alongMax[i] });
        }

        LogOpenEnds(result, corners, logger, logOpenEnds, "merge-open-ends");

        return result;
    }

    // Незамкнутый конец — точка конца линии (AlongMin/AlongMax), не близкая (дальше _parallelOffsetFt)
    // ни к одному замкнутому углу. Логируется только при logOpenEnds (3.2, общий merge), в 3.1 шумно.
    private static void LogOpenEnds(
        IReadOnlyList<RoomLine> lines,
        List<TopologyPoint> corners,
        ILogger? logger,
        bool enabled,
        string tag)
    {
        if (!enabled || logger is null)
        {
            return;
        }

        var openEnds = new StringBuilder();
        int count = 0;
        foreach (RoomLine line in lines)
        {
            var span = new RoomLineCornerJoin.AxisSpan(
                line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset);
            int lengthMm = (int)UnitManager.FootToWholeMm(line.AlongMax - line.AlongMin);

            if (!IsEndNearCorner(span, line.AlongMin, corners))
            {
                AppendOpenEnd(openEnds, line, lengthMm, "min");
                count++;
            }

            if (!IsEndNearCorner(span, line.AlongMax, corners))
            {
                AppendOpenEnd(openEnds, line, lengthMm, "max");
                count++;
            }
        }

        if (count > 0)
        {
            logger.LogDebug("{Tag} {Count}: [{Ends}]", tag, count, openEnds);
        }
    }

    private static bool IsEndNearCorner(
        RoomLineCornerJoin.AxisSpan span, double along, List<TopologyPoint> corners)
    {
        TopologyPoint end = RoomLineCornerJoin.PointAt(span, along);
        foreach (TopologyPoint corner in corners)
        {
            if (RoomLineCornerJoin.IsNearCorner(end, corner, _parallelOffsetFt))
            {
                return true;
            }
        }

        return false;
    }

    private static void AppendOpenEnd(StringBuilder openEnds, RoomLine line, int lengthMm, string side)
    {
        if (openEnds.Length > 0)
        {
            _ = openEnds.Append(", ");
        }

        _ = openEnds.Append(GetRawElementId(line.Dominant.BoundaryElementId))
            .Append(" (").Append(lengthMm).Append(" mm, ").Append(side).Append(')');
    }

    private static void CountCornerExtension(
        double beforeMin,
        double beforeMax,
        RoomLineCornerJoin.AxisSpan after,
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

    private static List<RoomLine> MergeNearest(
        IReadOnlyList<RoomLine> rawLines,
        bool preferShort,
        StringBuilder? droppedInvisibleIds,
        ref int droppedInvisible)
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

        // После пустой очереди: линии веса Invisible (одиночки и склейки Invisible между собой).
        return DropEntirelyInvisible(active.Values, droppedInvisibleIds, ref droppedInvisible);
    }

    private static bool IsSmallRoom(IReadOnlyList<RoomLine> lines) =>
        lines.Count > 0
        && UnitManager.FootSqToMeterSq(lines[0].Dominant.Room.Area) < DimensionThresholds.SmallRoomAreaM2;

    private static List<RoomLine> DropEntirelyInvisible(
        IEnumerable<RoomLine> lines,
        StringBuilder? droppedInvisibleIds,
        ref int droppedInvisible)
    {
        var kept = new List<RoomLine>();
        foreach (RoomLine line in lines)
        {
            if (IsEntirelyInvisible(line))
            {
                droppedInvisible++;
                if (droppedInvisibleIds is not null)
                {
                    RoomLineLog.AppendIdWithMm(
                        droppedInvisibleIds,
                        line.Dominant.BoundaryElementId,
                        UnitManager.FootToWholeMm(Length(line)));
                }

                continue;
            }

            kept.Add(line);
        }

        return kept;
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

        if (IsEntirelyInvisible(left) || IsEntirelyInvisible(right))
        {
            return perpGap <= _invisibleMergePerpFt
                && alongGap <= ResolveCollinearGapFt(left, right) * DimensionThresholds.InvisibleMergeAlongGapFactor;
        }

        return perpGap <= _parallelOffsetFt && alongGap <= ResolveCollinearGapFt(left, right);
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

    private static long GetRawElementId(ElementId id) =>
#if NET5_0_OR_GREATER || REVIT2024
        id.Value;
#else
        id.IntegerValue;
#endif
}
