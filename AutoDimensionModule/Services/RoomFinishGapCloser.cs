using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Результат закрытия разрывов finish-контура на стадии 02: линии с дотянутыми концами,
// точки закрытых углов Г (передаются в MergeInsideRoom — снятие коротких торцов на 03
// по-прежнему видит эти углы) и счётчики для лога finish-closure.
internal sealed record RoomFinishClosure(List<RoomLine> Lines, List<TopologyPoint> Corners, int GapBridges, int CornerExtensions);

// Стадия 02, до локального merge (03): дотяг концов finish-линий — коллинеарные разрывы по тем же
// допускам, что у merge (Δperp ≤ FinishBoundaryMergeMm, along-gap ≤ CollinearGapMm, ×3 с RoomHole),
// и углы Г через RoomLineCornerJoin (CornerJoinMaxMm). Линии не группируются и не снимаются:
// удлиняется только конец короткой линии до конца длинной (точной проекцией точки), поэтому
// merge на 03 даёт тот же along-интервал. Вес Invisible не дотягивается — его правила
// (мост 50 мм / 1 % или снятие) остаются в MergeNearest на 03.
internal static class RoomFinishGapCloser
{
    private static readonly double _parallelTolerance = Math.Sin(RoomLineMergeOrdering.BucketDegrees * Math.PI / 180.0);
    private static readonly double _perpMaxFt = UnitManager.MmToFoot(DimensionThresholds.FinishBoundaryMergeMm);
    private static readonly double _collinearGapFt = UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);
    private static readonly double _roomHoleCollinearGapFt = UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm * DimensionThresholds.RoomHoleMergeGapFactor);
    private static readonly double _cornerJoinMaxFt = UnitManager.MmToFoot(DimensionThresholds.CornerJoinMaxMm);
    private const double AlongEpsilon = 1e-9;

    public static RoomFinishClosure Close(IReadOnlyList<RoomLine> roomLines)
    {
        var lines = new List<RoomLine>(roomLines);
        int gapBridges = BridgeCollinearGaps(lines);
        (int cornerExtensions, List<TopologyPoint> corners) = CloseCorners(lines);
        return new RoomFinishClosure(lines, corners, gapBridges, cornerExtensions);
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

    private static (int Extensions, List<TopologyPoint> Corners) CloseCorners(List<RoomLine> lines)
    {
        var corners = new List<TopologyPoint>();
        if (lines.Count < 2)
        {
            return (0, corners);
        }

        double[] alongMin = new double[lines.Count];
        double[] alongMax = new double[lines.Count];
        for (int i = 0; i < lines.Count; i++)
        {
            alongMin[i] = lines[i].AlongMin;
            alongMax[i] = lines[i].AlongMax;
        }

        int extensions = 0;
        for (int i = 0; i < lines.Count; i++)
        {
            for (int j = i + 1; j < lines.Count; j++)
            {
                if (lines[i].Weight == BoundaryWeight.Invisible || lines[j].Weight == BoundaryWeight.Invisible)
                {
                    continue;
                }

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

                extensions += CountExtensions(alongMin[i], alongMax[i], joinedLeft);
                extensions += CountExtensions(alongMin[j], alongMax[j], joinedRight);
                alongMin[i] = joinedLeft.AlongMin;
                alongMax[i] = joinedLeft.AlongMax;
                alongMin[j] = joinedRight.AlongMin;
                alongMax[j] = joinedRight.AlongMax;
                corners.Add(corner);
            }
        }

        for (int i = 0; i < lines.Count; i++)
        {
            if (alongMin[i] != lines[i].AlongMin || alongMax[i] != lines[i].AlongMax)
            {
                lines[i] = lines[i] with { AlongMin = alongMin[i], AlongMax = alongMax[i] };
            }
        }

        return (extensions, corners);
    }

    private static int CountExtensions(double beforeMin, double beforeMax, RoomLineCornerJoin.AxisSpan after)
    {
        int count = 0;
        if (after.AlongMin < beforeMin - AlongEpsilon)
        {
            count++;
        }

        if (after.AlongMax > beforeMax + AlongEpsilon)
        {
            count++;
        }

        return count;
    }

    private static double Length(RoomLine line) => line.AlongMax - line.AlongMin;
}
