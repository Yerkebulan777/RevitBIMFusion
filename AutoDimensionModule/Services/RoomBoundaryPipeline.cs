using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryPipeline
{
    // Шаги 04–13 — в порядке и с включением из DimensionAlgorithmSettings; выключенный шаг
    // пропускается без снимка. Id привязывается всегда последним.
    public static List<DimLine> Build(ViewPlan view, PlanHostSnapshot hosts, DimensionAlgorithmSettings settings)
    {
        List<Room> rooms = RoomBoundaryCollector.GetRoomsOnLevel(view);
        DimStepState[] roomSteps = [.. settings.StepsOf(roomScope: true)];
        List<DimLine> lines = DimensionRunProfile.Time(
            "RoomBoundaryPipeline.collect",
            () => RoomBoundaryCollector.CollectBoundaryLines(rooms, view, hosts, roomSteps));

        List<RoomHoleGridReach.Axis> wallAxes = RoomLineWallExtender.CollectWallAxes(view, hosts.CutElevation);
        var holeTargets = new RoomHoleGridReach.HoleTargets(
            RoomHoleTargetCollector.CollectGridAxes(view, hosts.CutElevation),
            RoomHoleTargetCollector.CollectThickWallAxes(view, hosts.CutElevation));

        foreach (DimStepState step in settings.StepsOf(roomScope: false))
        {
            if (!step.Enabled)
            {
                continue;
            }

            List<DimLine> input = lines;
            lines = DimensionRunProfile.Time(step.Step.ToString(), () => RunStep(step.Step, input, wallAxes, holeTargets));
            DimLineJournal.Snap(DimLineStyles.Of(step.Step), lines);
        }

        return DimensionRunProfile.Time(
            "RoomLineDimensionIdCollector",
            () => RoomLineDimensionIdCollector.Attach(lines, hosts));
    }

    private static List<DimLine> RunStep(DimStep step, List<DimLine> lines, List<RoomHoleGridReach.Axis> wallAxes, RoomHoleGridReach.HoleTargets holeTargets)
        => step switch
        {
            DimStep.Offset => RoomOffsetLineBuilder.ApplyOffset(lines, holeTargets.Walls),
            DimStep.CrossMerge => RoomLineMerger.Merge(lines, holeTargets.Walls),
            DimStep.Weight => RoomBoundaryFilter.DropShort(lines),
            DimStep.Nested => RoomBoundaryFilter.MergeNested(lines, holeTargets.Walls),
            DimStep.Extend => RoomLineWallExtender.Extend(lines, wallAxes, holeTargets),
            DimStep.Holes => RoomHolePairResolver.Apply(lines),
            DimStep.Shared => RoomBoundaryFilter.DropShared(lines),
            DimStep.Extra => RoomBoundaryFilter.DropExtra(lines),
            _ => throw new ArgumentOutOfRangeException(nameof(step), step, "Шаг не из группы плана."),
        };
}
