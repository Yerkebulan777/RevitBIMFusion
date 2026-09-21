using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

// Room boundary: внешний seam Build (02→07 + Attach). RB TX — снаружи у координатора.
// Внутренний seam Refine (03→cull, без Ids): View не нужен — targets собирает Build.
internal static class RoomBoundaryPipeline
{
    public static List<RoomLine> Build(ViewPlan view, PlanHostSnapshot hosts)
    {
        List<Room> rooms = RoomBoundaryCollector.GetRoomsOnLevel(view);
        List<RoomLine> stage02 = DimensionRunProfile.Time(
            "RoomBoundaryPipeline.collect",
            () => RoomBoundaryCollector.CollectBoundaryLines(rooms, view, hosts));

        List<AxisTarget> wallAxes = RoomLineWallExtender.CollectWallAxes(view, hosts.CutElevation);
        var holeTargets = new RoomHoleGridReach.HoleTargets(
            RoomHoleTargetCollector.CollectGridAxes(view, hosts.CutElevation),
            RoomHoleTargetCollector.CollectThickWallAxes(view, hosts.CutElevation));

        List<RoomLine> culled = Refine(stage02, wallAxes, holeTargets);
        return DimensionRunProfile.Time(
            "RoomLineDimensionIdCollector",
            () => RoomLineDimensionIdCollector.Attach(culled, hosts));
    }

    // 03 offset → extend → 06 merge → 07 hole-пары → 5.2–5.5 cull. DimensionElementIds — в Build/Attach.
    internal static List<RoomLine> Refine(
        IReadOnlyList<RoomLine> stage02Lines,
        IReadOnlyList<AxisTarget> wallAxes,
        RoomHoleGridReach.HoleTargets holeTargets)
    {
        List<RoomLine> offset = RoomOffsetLineBuilder.ApplyOffset(stage02Lines);
        List<RoomLine> extended = RoomLineWallExtender.Extend(offset, wallAxes, holeTargets);
        List<RoomLine> crossMerged = DimensionRunProfile.Time(
            "RoomLineMerger",
            () => RoomLineMerger.Merge(extended));
        List<RoomLine> holeResolved = RoomHolePairResolver.Apply(crossMerged, holeTargets);
        return DimensionRunProfile.Time(
            "RoomBoundaryFilter",
            () => RoomBoundaryFilter.Apply(holeResolved));
    }
}
