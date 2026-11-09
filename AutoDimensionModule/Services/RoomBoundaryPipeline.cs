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
        DimLineContext context,
        Func<List<DimLine>, List<DimLine>, (List<DimLine> Rooms, List<DimLine> Perimeter)> selectDuplicates)
    {
        if (!settings.RoomsEnabled)
        {
            RoomBoundaryCollector.PrepareRoomGeometry(view, hosts, context);
        }

        (List<DimLine> lines, List<DimLine> perimeter) = settings.RoomsEnabled
            ? DimensionRunProfile.MeasureDuration(
                "Room bounds",
                () => RoomBoundaryCollector.CollectBoundaryLines(
                    RoomBoundaryCollector.GetRoomsOnLevel(view), view, hosts,
                    [.. settings.GetStepsInGroup(StageGroup.Room)], [.. perimeterLines], context))
            : ([], [.. perimeterLines]);

        // Stage 11 runs before the cross-plan merge, on scored lines.
        (lines, perimeter) = selectDuplicates([.. lines.Select(context.EnsureScored)], [.. perimeter.Select(context.EnsureScored)]);

        foreach (DimStepState step in settings.GetStepsInGroup(StageGroup.Plan))
        {
            if (!step.Enabled)
            {
                continue;
            }

            (lines, perimeter) = DimensionRunProfile.MeasureDuration(
                DimensionSettingsCatalog.GetStage(step.Step).Title,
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
            "Faces to lines",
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
