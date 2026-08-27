using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Revit-обёртка стадии 07: BoundId ∪ стыки (Collect без хостов) ∪ нативный Outline на Cut Plane
// плюс фильтр перпендикуляра (`PlanHostSnapshot.CollectPerpendicularIds`).
internal static class RoomLineDimensionIdCollector
{
    private static readonly double PadFt = UnitManager.MmToFoot(DimensionThresholds.RoomDimensionIdOutlineMm);

    public static List<RoomLine> Attach(IReadOnlyList<RoomLine> lines, PlanHostSnapshot hosts)
    {
        var ownSegments = new List<List<RoomLineDimensionIds.BoundSegment>>(lines.Count);
        var neighbors = new List<RoomLineDimensionIds.BoundSegment>();
        foreach (RoomLine line in lines)
        {
            List<RoomLineDimensionIds.BoundSegment> own = BoundSegments(line);
            ownSegments.Add(own);
            neighbors.AddRange(own);
        }

        var result = new List<RoomLine>(lines.Count);
        for (int index = 0; index < lines.Count; index++)
        {
            RoomLine line = lines[index];
            RoomLineCornerJoin.AxisSpan span = new(
                line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset);
            var ids = new SortedSet<long>(RoomLineDimensionIds.Collect(span, [], ownSegments[index], neighbors, PadFt));
            foreach (long id in hosts.CollectPerpendicularIds(
                RoomLineCornerJoin.PointAt(span, span.AlongMin),
                RoomLineCornerJoin.PointAt(span, span.AlongMax),
                PadFt,
                PadFt,
                line.Direction))
            {
                _ = ids.Add(id);
            }

            result.Add(line with { DimensionElementIds = [.. ids] });
        }

        return result;
    }

    private static List<RoomLineDimensionIds.BoundSegment> BoundSegments(RoomLine line)
    {
        var segments = new List<RoomLineDimensionIds.BoundSegment>(line.Segments.Count);
        foreach (RoomBoundarySegment segment in line.Segments)
        {
            Line curve = segment.Segment;
            long id = segment.BoundaryElementId == ElementId.InvalidElementId
                ? 0
                : TopologyXyz.GetRawElementId(segment.BoundaryElementId);
            segments.Add(new RoomLineDimensionIds.BoundSegment(
                TopologyXyz.ToTopologyPoint(curve.GetEndPoint(0)),
                TopologyXyz.ToTopologyPoint(curve.GetEndPoint(1)),
                id));
        }

        return segments;
    }
}
