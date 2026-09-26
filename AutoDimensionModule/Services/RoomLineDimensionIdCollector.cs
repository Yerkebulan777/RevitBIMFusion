using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Revit-обёртка привязки Id: BoundId ∪ стыки ∪ Outline-полоса через outline-port snapshot.
internal static class RoomLineDimensionIdCollector
{
    private static double PadFt => UnitManager.MmToFoot(DimensionThresholds.DimensionIdOutlineMm);

    public static List<DimLine> Attach(IReadOnlyList<DimLine> lines, PlanHostSnapshot hosts)
    {
        List<List<DimensionLineIds.BoundSegment>> ownSegments = [.. lines.Select(line => BoundSegments(line, hosts.CutElevation))];
        DimensionLineIds.NeighborEndIndex neighborIndex = new([.. ownSegments.SelectMany(static own => own)]);

        var result = new List<DimLine>(lines.Count);
        for (int index = 0; index < lines.Count; index++)
        {
            DimLine line = lines[index];
            var ids = new SortedSet<long>(DimensionLineIds.CollectRoom(
                line.Span,
                ownSegments[index],
                neighborIndex,
                PadFt,
                hosts.CollectOutlineIds));
            ids.UnionWith(line.BoundaryElementIds.Select(ElementIdHelper.GetRaw));
            result.Add(line with { DimensionElementIds = [.. ids] });
        }

        return result;
    }

    // Уникальные BoundaryElementId линии (сегменты и Id, забранные Shared), без стыков и Outline.
    internal static IReadOnlyList<long> CollectBoundElementIds(DimLine line)
        => [.. new SortedSet<long>(line.BoundaryElementIds.Select(ElementIdHelper.GetRaw))];

    private static List<DimensionLineIds.BoundSegment> BoundSegments(DimLine line, double cutZ)
        => [.. line.Segments.Select(segment => new DimensionLineIds.BoundSegment(
            AtCut(segment.Segment.GetEndPoint(0), cutZ),
            AtCut(segment.Segment.GetEndPoint(1), cutZ),
            segment.BoundaryElementId == ElementId.InvalidElementId ? 0 : ElementIdHelper.GetRaw(segment.BoundaryElementId)))];

    private static XYZ AtCut(XYZ point, double cutZ) => new(point.X, point.Y, cutZ);
}
