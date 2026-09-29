using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// 04 Продление: короткая из пары параллельных дотягивается до торца длинной, линии не сливаются.
// Пороги общие со Слиянием: CollinearGapMm вдоль и MergePerpMm поперёк, вес не влияет. Угол Г здесь не закрывается.
internal static class RoomFinishGapCloser
{
    public static List<DimLine> Close(IReadOnlyList<DimLine> roomLines)
    {
        var lines = new List<DimLine>(roomLines);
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

        return lines;
    }

    private static bool BridgePair(List<DimLine> lines, int leftIndex, int rightIndex)
    {
        DimLine left = lines[leftIndex];
        DimLine right = lines[rightIndex];

        if (left.Weight == BoundaryWeight.Invisible || right.Weight == BoundaryWeight.Invisible)
        {
            return false;
        }

        int itemIndex;
        DimLine frame;
        DimLine item;

        if (left.Length >= right.Length)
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

        (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = item.ProjectInto(frame);

        double itemOvershoot = itemAlongMin - frame.AlongMax;
        double frameOvershoot = frame.AlongMin - itemAlongMax;
        double alongGap = Math.Max(0, Math.Max(itemOvershoot, frameOvershoot));
        double gapMax = UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);
        double perpMax = UnitManager.MmToFoot(DimensionThresholds.MergePerpMm);

        if (!SegmentMergePredicate.WithinPerpGap(frame.PerpOffset, itemPerpOffset, perpMax)
            || alongGap <= 1e-9
            || alongGap > gapMax)
        {
            return false;
        }

        bool itemAfterFrame = itemAlongMin - frame.AlongMax >= frame.AlongMin - itemAlongMax;
        XYZ frameEnd = RoomLineCornerJoin.PointAt(frame.Span, itemAfterFrame ? frame.AlongMax : frame.AlongMin);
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
}
