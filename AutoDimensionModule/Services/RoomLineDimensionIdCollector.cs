using Autodesk.Revit.DB;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

// Revit-обёртка стадии 07: оси стен вида → чистый Collect → DimensionElementIds на финальной линии.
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

        var result = new List<RoomLine>(lines.Count);
        foreach (RoomLine line in lines)
        {
            result.Add(line with { DimensionElementIds = RoomLineDimensionIds.Collect(SpanOf(line), BoundIds(line), walls) });
        }

        return result;
    }

    private static RoomLineCornerJoin.AxisSpan SpanOf(RoomLine line) =>
        new(line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset);

    private static List<long> BoundIds(RoomLine line)
    {
        var ids = new List<long>(line.Segments.Count);
        foreach (RoomBoundarySegment segment in line.Segments)
        {
            if (segment.BoundaryElementId == ElementId.InvalidElementId)
            {
                continue;
            }

            ids.Add(TopologyXyz.GetRawElementId(segment.BoundaryElementId));
        }

        return ids;
    }
}
