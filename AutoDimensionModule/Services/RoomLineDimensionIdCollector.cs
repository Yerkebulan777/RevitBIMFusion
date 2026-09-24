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
        var ownSegments = new List<List<DimensionLineIds.BoundSegment>>(lines.Count);
        var neighbors = new List<DimensionLineIds.BoundSegment>();
        foreach (DimLine line in lines)
        {
            List<DimensionLineIds.BoundSegment> own = BoundSegments(line, hosts.CutElevation);
            ownSegments.Add(own);
            neighbors.AddRange(own);
        }

        DimensionLineIds.NeighborEndIndex neighborIndex = new(neighbors);

        var result = new List<DimLine>(lines.Count);
        for (int index = 0; index < lines.Count; index++)
        {
            DimLine line = lines[index];
            RoomLineCornerJoin.AxisSpan span = new(
                line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset);
            var ids = new SortedSet<long>(DimensionLineIds.CollectRoom(
                span,
                ownSegments[index],
                neighborIndex,
                PadFt,
                hosts.CollectOutlineIds));
            foreach (ElementId id in line.BoundaryElementIds)
            {
                _ = ids.Add(ElementIdHelper.GetRaw(id));
            }

            result.Add(line with { DimensionElementIds = [.. ids] });
        }

        return result;
    }

    // Уникальные BoundaryElementId линии (сегменты и Id, забранные Shared), без стыков и Outline.
    internal static IReadOnlyList<long> CollectBoundElementIds(DimLine line)
    {
        var ids = new SortedSet<long>();
        foreach (ElementId id in line.BoundaryElementIds)
        {
            _ = ids.Add(ElementIdHelper.GetRaw(id));
        }

        return [.. ids];
    }

    private static List<DimensionLineIds.BoundSegment> BoundSegments(DimLine line, double cutZ)
    {
        var segments = new List<DimensionLineIds.BoundSegment>(line.Segments.Count);
        foreach (RoomBoundarySegment segment in line.Segments)
        {
            Line curve = segment.Segment;
            long id = segment.BoundaryElementId == ElementId.InvalidElementId
                ? 0
                : ElementIdHelper.GetRaw(segment.BoundaryElementId);
            XYZ start = curve.GetEndPoint(0);
            XYZ end = curve.GetEndPoint(1);
            XYZ cutStart = new(start.X, start.Y, cutZ);
            XYZ cutEnd = new(end.X, end.Y, cutZ);
            segments.Add(new DimensionLineIds.BoundSegment(cutStart, cutEnd, id));
        }

        return segments;
    }
}
