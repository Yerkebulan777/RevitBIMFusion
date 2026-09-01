using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Стадия 02, до локального merge: дотяг концов finish-линий — только коллинеарные разрывы
// по тем же допускам, что у merge. Угол Г здесь не закрывается.
internal static class RoomFinishGapCloser
{
    public static List<RoomLine> Close(IReadOnlyList<RoomLine> roomLines)
    {
        var lines = new List<RoomLine>(roomLines);
        BridgeCollinearGaps(lines);
        return lines;
    }

    private static void BridgeCollinearGaps(List<RoomLine> lines)
    {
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
                        changed = true;
                    }
                }
            }
        }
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

        if (!VectorHelper.IsParallel(frame.Direction, item.Direction)
            || !VectorHelper.AreCoDirectional(frame.Perpendicular, item.Perpendicular))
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
        double itemOvershoot = itemAlongMin - frame.AlongMax;
        double frameOvershoot = frame.AlongMin - itemAlongMax;
        double alongGap = Math.Max(0, Math.Max(itemOvershoot, frameOvershoot));
        bool holePair = frame.Weight == BoundaryWeight.RoomHole || item.Weight == BoundaryWeight.RoomHole;
        double holeGap = UnitManager.MmToFoot(DimensionThresholds.HoleCollinearMergeGap);
        double collinearGap = UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);
        double gapMax = holePair ? holeGap : collinearGap;
        double finishMergeFt = UnitManager.MmToFoot(DimensionThresholds.FinishBoundaryMergeMm);

        if (perpGap > finishMergeFt || alongGap <= 1e-9 || alongGap > gapMax)
        {
            return false;
        }

        bool itemAfterFrame = itemAlongMin - frame.AlongMax >= frame.AlongMin - itemAlongMax;
        XYZ frameEnd = RoomLineCornerJoin.PointAt(
            new RoomLineCornerJoin.AxisSpan(frame.Direction, frame.Perpendicular, frame.AlongMin, frame.AlongMax, frame.PerpOffset),
            itemAfterFrame ? frame.AlongMax : frame.AlongMin);
        double endAlongItem = frameEnd.DotProduct(item.Direction);

        if (itemAfterFrame)
        {
            if (endAlongItem >= item.AlongMin - 1e-9)
            {
                return false;
            }

            lines[itemIndex] = item with { AlongMin = endAlongItem };
        }
        else
        {
            if (endAlongItem <= item.AlongMax + 1e-9)
            {
                return false;
            }

            lines[itemIndex] = item with { AlongMax = endAlongItem };
        }

        return true;
    }

    private static double Length(RoomLine line)
    {
        return line.AlongMax - line.AlongMin;
    }
}
