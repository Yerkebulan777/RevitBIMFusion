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

        var pair = RoomLineMerger.MergeFrame.Of(left, right);
        if (!pair.IsCoaxial(UnitManager.MmToFoot(DimensionThresholds.MergePerpMm)))
        {
            return false;
        }

        DimLine frame = pair.Frame;
        DimLine item = pair.Item;
        int itemIndex = ReferenceEquals(item, right) ? rightIndex : leftIndex;
        double itemOvershoot = pair.ItemAlongMin - frame.AlongMax;
        double frameOvershoot = frame.AlongMin - pair.ItemAlongMax;
        double alongGap = Math.Max(0, Math.Max(itemOvershoot, frameOvershoot));
        if (alongGap <= 1e-9 || alongGap > UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm))
        {
            return false;
        }

        bool itemAfterFrame = itemOvershoot >= frameOvershoot;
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
