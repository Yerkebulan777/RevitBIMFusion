using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryPipeline
{
    public static (List<DimLine> Rooms, List<DimLine> Perimeter) BuildDimensionLines(
        ViewPlan view,
        PlanHostSnapshot hosts,
        DimensionAlgorithmSettings settings,
        IReadOnlyList<DimLine> perimeterLines,
        PlanLineDimensioner.GeometryCache geometry,
        IReadOnlyList<PlanWallAxes.Axis> thickWalls,
        TraceIds traceIds,
        PlanViewRun run)
    {
        var references = new DimensionReferenceCounter(view, geometry, hosts, run);
        List<Room> rooms = RoomBoundaryCollector.GetRoomsOnLevel(view);
        DimStepState[] roomSteps = [.. settings.GetStepsInGroup(StageGroup.Room)];
        List<PlanWallAxes.Axis> wallAxes = RoomLineWallExtender.CollectWallAxes(view, hosts.CutElevation);
        var context = new DimLineContext(view, references, wallAxes, thickWalls, traceIds);
        (List<DimLine> lines, List<DimLine> perimeter) = DimensionRunProfile.MeasureDuration(
            "Границы помещений",
            () => RoomBoundaryCollector.CollectBoundaryLines(
                rooms,
                view,
                hosts,
                roomSteps,
                [.. perimeterLines],
                context));

        foreach (DimStepState step in settings.GetStepsInGroup(StageGroup.Plan))
        {
            if (!step.Enabled)
            {
                continue;
            }

            (lines, perimeter) = DimensionRunProfile.MeasureDuration(
                DimensionSettingsCatalog.GetStageTitle(step.Step),
                () => step.Step switch
                {
                    DimStep.CrossMerge => SplitPerimeter(RoomLineMerger.MergeAcrossRooms([.. lines, .. perimeter], context)),
                    _ => throw new ArgumentOutOfRangeException(nameof(settings), step, "Шаг не из группы плана."),
                });
            lines = [.. lines.Select(context.ResolveBoundarySources)];
            perimeter = [.. perimeter.Select(context.ResolveBoundarySources)];
            DimLineJournal.CaptureSnapshot(DimLineStyles.GetLayerName(step.Step), lines, perimeter);
        }

        List<DimLine> roomLines = DimensionRunProfile.MeasureDuration(
            "Привязка граней к линиям",
            () => RoomLineDimensionIdCollector.AttachNearbyElementIds(lines, hosts));
        return ([.. roomLines.Select(context.EnsureScored)], [.. perimeter.Select(context.EnsureScored)]);
    }

    private static (List<DimLine> Rooms, List<DimLine> Perimeter) SplitPerimeter(IEnumerable<DimLine> merged)
    {
        var rooms = new List<DimLine>();
        var keptPerimeter = new List<DimLine>();
        foreach (DimLine line in merged)
        {
            if (line.IsPerimeter)
            {
                keptPerimeter.Add(line);
            }
            else
            {
                rooms.Add(line);
            }
        }

        return (rooms, keptPerimeter);
    }
}
