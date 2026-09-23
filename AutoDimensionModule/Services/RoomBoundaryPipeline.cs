using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryPipeline
{
    public static List<DimLine> Build(ViewPlan view, PlanHostSnapshot hosts)
    {
        List<Room> rooms = RoomBoundaryCollector.GetRoomsOnLevel(view);
        List<DimLine> lines = DimensionRunProfile.Time(
            "RoomBoundaryPipeline.collect",
            () => RoomBoundaryCollector.CollectBoundaryLines(rooms, view, hosts));

        List<AxisTarget> wallAxes = RoomLineWallExtender.CollectWallAxes(view, hosts.CutElevation);
        var holeTargets = new RoomHoleGridReach.HoleTargets(
            RoomHoleTargetCollector.CollectGridAxes(view, hosts.CutElevation),
            RoomHoleTargetCollector.CollectThickWallAxes(view, hosts.CutElevation));

        lines = RoomOffsetLineBuilder.ApplyOffset(lines);
        DimLineJournal.Snap(DimLineStyles.Offset, lines);
        lines = RoomLineWallExtender.Extend(lines, wallAxes, holeTargets);
        DimLineJournal.Snap(DimLineStyles.Extend, lines);

        lines = DimensionRunProfile.Time("RoomLineMerger", () => RoomLineMerger.Merge(lines));
        lines = RoomHolePairResolver.WithWallGaps(lines, holeTargets.Walls);
        DimLineJournal.Snap(DimLineStyles.CrossMerge, lines);

        lines = RoomBoundaryFilter.MergeNested(lines, holeTargets.Walls);
        DimLineJournal.Snap(DimLineStyles.Nested, lines);

        lines = RoomHolePairResolver.Apply(lines, holeTargets);
        lines = RoomHolePairResolver.WithWallGaps(lines, holeTargets.Walls);
        // Дотянутый победитель пары поглощает линии той же стороны, которые теперь покрывает.
        lines = RoomBoundaryFilter.MergeNested(lines, holeTargets.Walls);
        DimLineJournal.Snap(DimLineStyles.Holes, lines);

        lines = DimensionRunProfile.Time(
            "RoomBoundaryFilter",
            () => RoomBoundaryFilter.Apply(lines));

        return DimensionRunProfile.Time(
            "RoomLineDimensionIdCollector",
            () => RoomLineDimensionIdCollector.Attach(lines, hosts));
    }
}
