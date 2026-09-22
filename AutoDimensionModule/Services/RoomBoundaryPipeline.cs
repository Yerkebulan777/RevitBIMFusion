using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

// Room boundary: Build останавливается по AutoDimensionStop.
internal static class RoomBoundaryPipeline
{
    public static List<DimLine> Build(ViewPlan view, PlanHostSnapshot hosts, AutoDimensionStop stop)
    {
        List<Room> rooms = RoomBoundaryCollector.GetRoomsOnLevel(view);
        List<DimLine> lines = DimensionRunProfile.Time(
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
        lines = RoomHolePairResolver.WithWallGaps(lines, holeTargets.Walls);
        if (stop == AutoDimensionStop.Merge)
        {
            return lines;
        }

        lines = RoomHolePairResolver.Apply(lines, holeTargets);
        lines = RoomHolePairResolver.WithWallGaps(lines, holeTargets.Walls);
        lines = DimensionRunProfile.Time(
            "RoomBoundaryFilter",
            () => RoomBoundaryFilter.Apply(lines, holeTargets.Walls));
        if (stop == AutoDimensionStop.Filter)
        {
            return lines;
        }

        return DimensionRunProfile.Time(
            "RoomLineDimensionIdCollector",
            () => RoomLineDimensionIdCollector.Attach(lines, hosts));
    }
}
