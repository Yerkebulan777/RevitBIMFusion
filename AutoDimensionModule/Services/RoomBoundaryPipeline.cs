using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

// Room boundary: Build останавливается по AutoDimensionStop. RB TX — снаружи у координатора.
internal static class RoomBoundaryPipeline
{
    public static List<RoomLine> Build(ViewPlan view, PlanHostSnapshot hosts, AutoDimensionStop stop)
    {
        List<Room> rooms = RoomBoundaryCollector.GetRoomsOnLevel(view);
        List<RoomLine> lines = DimensionRunProfile.Time(
            "RoomBoundaryPipeline.collect",
            () => RoomBoundaryCollector.CollectBoundaryLines(rooms, view, hosts));

        if (stop == AutoDimensionStop.Finish)
        {
            return lines;
        }

        List<AxisTarget> wallAxes = RoomLineWallExtender.CollectWallAxes(view, hosts.CutElevation);
        var holeTargets = new RoomHoleGridReach.HoleTargets(
            RoomHoleTargetCollector.CollectGridAxes(view, hosts.CutElevation),
            RoomHoleTargetCollector.CollectThickWallAxes(view, hosts.CutElevation));

        lines = RoomOffsetLineBuilder.ApplyOffset(lines);
        lines = RoomLineWallExtender.Extend(lines, wallAxes, holeTargets);
        if (stop == AutoDimensionStop.Offset)
        {
            return lines;
        }

        lines = DimensionRunProfile.Time("RoomLineMerger", () => RoomLineMerger.Merge(lines));
        if (stop == AutoDimensionStop.Merge)
        {
            return lines;
        }

        lines = RoomHolePairResolver.Apply(lines, holeTargets);
        lines = DimensionRunProfile.Time("RoomBoundaryFilter", () => RoomBoundaryFilter.Apply(lines));
        return DimensionRunProfile.Time(
            "RoomLineDimensionIdCollector",
            () => RoomLineDimensionIdCollector.Attach(lines, hosts));
    }
}
