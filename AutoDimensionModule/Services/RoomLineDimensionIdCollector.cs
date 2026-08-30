using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Revit-обёртка стадии 07: BoundId ∪ стыки ∪ Outline-полоса через outline-port snapshot.
internal static class RoomLineDimensionIdCollector
{
    private static readonly double PadFt = UnitManager.MmToFoot(DimensionThresholds.DimensionIdOutlineMm);

    public static List<RoomLine> Attach(IReadOnlyList<RoomLine> lines, PlanHostSnapshot hosts)
    {
        var ownSegments = new List<List<DimensionLineIds.BoundSegment>>(lines.Count);
        var neighbors = new List<DimensionLineIds.BoundSegment>();
        foreach (RoomLine line in lines)
        {
            List<DimensionLineIds.BoundSegment> own = BoundSegments(line);
            ownSegments.Add(own);
            neighbors.AddRange(own);
        }

        var result = new List<RoomLine>(lines.Count);
        for (int index = 0; index < lines.Count; index++)
        {
            RoomLine line = lines[index];
            RoomLineCornerJoin.AxisSpan span = new(
                line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset);
            IReadOnlyList<long> ids = DimensionLineIds.CollectRoom(
                span,
                ownSegments[index],
                neighbors,
                PadFt,
                hosts.CollectOutlineIds);

            result.Add(line with { DimensionElementIds = [.. ids] });
        }

        return result;
    }

    // Уникальные BoundId сегментов (без стыков и Outline) — density Placer / DBG room-drop.
    internal static IReadOnlyList<long> CollectBoundElementIds(RoomLine line)
    {
        var ids = new SortedSet<long>();
        foreach (RoomBoundarySegment segment in line.Segments)
        {
            if (segment.BoundaryElementId == ElementId.InvalidElementId)
            {
                continue;
            }

            _ = ids.Add(TopologyXyz.GetRawElementId(segment.BoundaryElementId));
        }

        return [.. ids];
    }

    private static List<DimensionLineIds.BoundSegment> BoundSegments(RoomLine line)
    {
        var segments = new List<DimensionLineIds.BoundSegment>(line.Segments.Count);
        foreach (RoomBoundarySegment segment in line.Segments)
        {
            Line curve = segment.Segment;
            long id = segment.BoundaryElementId == ElementId.InvalidElementId
                ? 0
                : TopologyXyz.GetRawElementId(segment.BoundaryElementId);
            segments.Add(new DimensionLineIds.BoundSegment(
                TopologyXyz.ToTopologyPoint(curve.GetEndPoint(0)),
                TopologyXyz.ToTopologyPoint(curve.GetEndPoint(1)),
                id));
        }

        return segments;
    }
}
