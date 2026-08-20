using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Результат закрытия коллинеарных разрывов finish-контура на стадии 02: линии с дотянутыми
// концами и счётчик мостов для лога finish-closure. Угол Г закрывается один раз на 03,
// после локального merge (`RoomLineMerger.MergeInsideRoom`).
internal sealed record RoomFinishClosure(List<RoomLine> Lines, int GapBridges);

// Стадия 02, до локального merge (03): дотяг концов finish-линий — только коллинеарные разрывы
// по тем же допускам, что у merge (параллельность и сонаправленные нормали ≤ 0.5°,
// Δperp ≤ FinishBoundaryMergeMm, along-gap ≤ CollinearGapMm, ×3 с RoomHole). Линии не
// группируются и не снимаются: удлиняется только конец короткой линии
// до конца длинной (точной проекцией точки), поэтому merge на 03 даёт тот же along-интервал.
// Вес Invisible не дотягивается — его правила (мост 50 мм / 1 % или снятие) остаются в
// Merge на 03. Угол Г здесь не закрывается.
internal static class RoomFinishGapCloser
{
    private static readonly double _parallelTolerance = RoomLineAngleTolerance.MergePairParallelSin;
    private static readonly double _perpMaxFt = UnitManager.MmToFoot(DimensionThresholds.FinishBoundaryMergeMm);
    private static readonly double _collinearGapFt = UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);
    private static readonly double _roomHoleCollinearGapFt = UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm * DimensionThresholds.RoomHoleMergeGapFactor);
    private const double AlongEpsilon = 1e-9;

    public static RoomFinishClosure Close(IReadOnlyList<RoomLine> roomLines)
    {
        var lines = new List<RoomLine>(roomLines);
        int gapBridges = BridgeCollinearGaps(lines);
        return new RoomFinishClosure(lines, gapBridges);
    }

    private static int BridgeCollinearGaps(List<RoomLine> lines)
    {
        int bridges = 0;

        // Повторный проход, пока хоть один зазор закрылся: рост интервалов уменьшает соседние
        // зазоры, одиночного прохода по парам не всегда достаточно.
        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int i = 0; i < lines.Count; i++)
            {
                for (int j = i + 1; j < lines.Count; j++)
                {
                    if (BridgePair(lines, i, j))
                    {
                        bridges++;
                        changed = true;
                    }
                }
            }
        }

        return bridges;
    }

    private static bool BridgePair(List<RoomLine> lines, int leftIndex, int rightIndex)
    {
        RoomLine left = lines[leftIndex];
        RoomLine right = lines[rightIndex];

        if (left.Weight == BoundaryWeight.Invisible || right.Weight == BoundaryWeight.Invisible)
        {
            return false;
        }

        int itemIndex;
        RoomLine frame;
        RoomLine item;
        if (Length(left) >= Length(right))
        {
            frame = left;
            item = right;
            itemIndex = rightIndex;
        }
        else
        {
            frame = right;
            item = left;
            itemIndex = leftIndex;
        }

        if (!SegmentMergePredicate.AreParallel(frame.Direction, item.Direction, _parallelTolerance)
            || !RoomLineAngleTolerance.AreCoDirectional(frame.Perpendicular.Dot(item.Perpendicular)))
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

        double perpGap = Math.Abs(frame.PerpOffset - itemPerpOffset);
        double alongGap = Math.Max(
            0,
            Math.Max(itemAlongMin - frame.AlongMax, frame.AlongMin - itemAlongMax));
        double gapMax = frame.Weight == BoundaryWeight.RoomHole || item.Weight == BoundaryWeight.RoomHole
            ? _roomHoleCollinearGapFt
            : _collinearGapFt;

        if (perpGap > _perpMaxFt || alongGap <= AlongEpsilon || alongGap > gapMax)
        {
            return false;
        }

        bool itemAfterFrame = itemAlongMin - frame.AlongMax >= frame.AlongMin - itemAlongMax;
        TopologyPoint frameEnd = RoomLineCornerJoin.PointAt(
            new RoomLineCornerJoin.AxisSpan(
                frame.Direction, frame.Perpendicular, frame.AlongMin, frame.AlongMax, frame.PerpOffset),
            itemAfterFrame ? frame.AlongMax : frame.AlongMin);
        double endAlongItem = frameEnd.Dot(item.Direction);

        RoomLine extended;
        if (itemAfterFrame)
        {
            if (endAlongItem >= item.AlongMin - AlongEpsilon)
            {
                return false;
            }

            extended = item with { AlongMin = endAlongItem };
        }
        else
        {
            if (endAlongItem <= item.AlongMax + AlongEpsilon)
            {
                return false;
            }

            extended = item with { AlongMax = endAlongItem };
        }

        lines[itemIndex] = extended;
        return true;
    }

    private static double Length(RoomLine line) => line.AlongMax - line.AlongMin;
}
