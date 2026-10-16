using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// BoundId и Outline-полоса; Id углов уже собраны на этапе 05.
internal static class RoomLineDimensionIdCollector
{
    private static double PadFt => UnitManager.MmToFoot(DimensionThresholds.ElementSearchMm);

    // После шагов плана: очистка Id победителя малого помещения и полоса Outline.
    public static List<DimLine> Attach(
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
                Dictionary<long, XYZ> directions = wallDirections ??= WallDirections(hosts);
                line = line.WithPerpendicularWallsOnly(raw => directions.TryGetValue(raw, out XYZ? direction) ? [direction] : []);
            }

            var ids = new SortedSet<long>(hosts.CollectOutlineIds(line.Span, PadFt));
            ids.UnionWith(line.BoundaryElementIds.Select(ElementIdHelper.GetRaw));
            result.Add(line with { DimensionElementIds = [.. ids] });
        }

        return result;
    }

    // Ось прямых стен вида по Id. Дуга и колонна сюда не входят: их Id остаётся.
    private static Dictionary<long, XYZ> WallDirections(PlanHostSnapshot hosts)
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

    // Уникальные BoundaryElementId линии (свои, Id угла и Id, забранные Shared), без Outline.
    internal static IReadOnlyList<long> CollectBoundElementIds(DimLine line)
        => [.. new SortedSet<long>(line.BoundaryElementIds.Select(ElementIdHelper.GetRaw))];
}
