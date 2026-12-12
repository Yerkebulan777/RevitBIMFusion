using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineDimensionIdCollector
{
    private static double PadFt => UnitManager.MmToFoot(DimensionThresholds.ElementSearchMm);

    public static List<DimLine> AttachNearbyElementIds(
        IReadOnlyList<DimLine> lines,
        PlanHostSnapshot hosts)
    {
        Dictionary<long, XYZ>? wallDirections = null;
        var result = new List<DimLine>(lines.Count);
        for (int index = 0; index < lines.Count; index++)
        {
            DimLine line = lines[index];
            if (line.PerpendicularOnly)
            {
                Dictionary<long, XYZ> directions = wallDirections ??= CollectWallDirections(hosts);
                line = line.WithPerpendicularWallsOnly(raw => directions.TryGetValue(raw, out XYZ? direction) ? [direction] : []);
            }

            var ids = new SortedSet<long>(hosts.CollectOutlineIds(line.Span, PadFt));
            ids.UnionWith(line.BoundaryElementIds.Select(ElementIdHelper.GetRaw));
            result.Add(line with { DimensionElementIds = [.. ids] });
        }

        return result;
    }

    internal static Dictionary<long, XYZ> CollectWallDirections(PlanHostSnapshot hosts)
    {
        var directions = new Dictionary<long, XYZ>();
        foreach (PlanHostSnapshot.Host host in hosts.Hosts)
        {
            if (host.IsWall && host.LocationCurve is Line axis)
            {
                directions[ElementIdHelper.GetRaw(host.Id)] = axis.Direction;
            }
        }

        return directions;
    }

    internal static IReadOnlyList<long> CollectBoundElementIds(DimLine line)
        => [.. new SortedSet<long>(line.BoundaryElementIds.Select(ElementIdHelper.GetRaw))];
}
