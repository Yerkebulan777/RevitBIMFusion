using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Pipeline;
using AutoDimensionModule.Settings;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Rooms;

internal static class RoomLineDimensionIdCollector
{
    private static double PadFt => UnitManager.MmToFoot(DimensionThresholds.ElementSearchMm);

    public static List<DimLine> AttachNearbyElementIds(
        IReadOnlyList<DimLine> lines,
        PlanHostSnapshot hosts)
    {
        var result = new List<DimLine>(lines.Count);
        for (int index = 0; index < lines.Count; index++)
        {
            DimLine line = lines[index];
            if (line.PerpendicularOnly)
            {
                line = line.WithPerpendicularWallsOnly(raw => hosts.WallDirections.TryGetValue(raw, out XYZ? direction) ? [direction] : []);
            }

            var ids = new SortedSet<long>(hosts.CollectOutlineIds(line.Span, PadFt));
            ids.UnionWith(line.BoundaryElementIds.Select(ElementIdHelper.GetRaw));
            result.Add(line with { DimensionElementIds = [.. ids] });
        }

        return result;
    }

    internal static IReadOnlyList<long> CollectBoundElementIds(DimLine line)
    {
        HashSet<long> ids = line.BoundaryRawIds;
        ids.Remove(ElementIdHelper.GetRaw(ElementId.InvalidElementId));
        long[] sorted = [.. ids];
        Array.Sort(sorted);
        return sorted;
    }
}
