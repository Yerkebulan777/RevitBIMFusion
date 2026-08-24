using Autodesk.Revit.DB;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

// Revit-обёртка стадии 07: оси стен вида + исходные finish-сегменты → чистый Collect →
// DimensionElementIds на финальной линии.
internal static class RoomLineDimensionIdCollector
{
    public static List<RoomLine> Attach(IReadOnlyList<RoomLine> lines, View view)
    {
        List<AxisTarget> axes = RoomLineWallExtender.CollectWallAxes(view);
        var walls = new List<RoomLineDimensionIds.WallAxis>(axes.Count);
        foreach (AxisTarget axis in axes)
        {
            walls.Add(new RoomLineDimensionIds.WallAxis(
                TopologyXyz.ToTopologyPoint(axis.Start),
                TopologyXyz.ToTopologyPoint(axis.Direction),
                axis.Length,
                TopologyXyz.GetRawElementId(axis.Id)));
        }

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
            result.Add(line with
            {
                DimensionElementIds = RoomLineDimensionIds.Collect(SpanOf(line), walls, ownSegments[index], neighbors),
            });
        }

        return result;
    }

    private static RoomLineCornerJoin.AxisSpan SpanOf(RoomLine line) =>
        new(line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset);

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
