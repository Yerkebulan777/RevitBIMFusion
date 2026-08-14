using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Диагностика линий, оставшихся без коллинеарного партнёра после MergeNearest: какие не слились и
// почему. Лог merge-singles: — grep-цель журнала (см. AGENTS.md), поэтому вынесена в partial, а не удалена.
internal static partial class RoomLineMerger
{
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

        var alongGapIds = new RoomLineIds();
        var perpGapIds = new RoomLineIds();
        var counterIds = new RoomLineIds();
        var noNeighborIds = new RoomLineIds();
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
                    alongGapIds.AddLine(line);
                    break;
                case SingleReason.PerpGap:
                    perpGapIds.AddLine(line);
                    break;
                case SingleReason.CounterParallel:
                    counterIds.AddLine(line);
                    break;
                default:
                    noNeighborIds.AddLine(line);
                    break;
            }
        }

        int total = alongGapIds.Count + perpGapIds.Count + counterIds.Count + noNeighborIds.Count;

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

    private static void AppendCategory(List<string> parts, string label, RoomLineIds ids)
    {
        if (ids.Count == 0)
        {
            return;
        }

        parts.Add(label + " " + ids.Count + " [" + ids + "]");
    }
}
