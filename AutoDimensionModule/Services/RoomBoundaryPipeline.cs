using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryPipeline
{
    /// <summary>Room and perimeter lines through the room stages (04–09), scored.</summary>
    public static RunLines BuildBoundaryLines(
        ViewPlan view, PlanHostSnapshot hosts, DimensionAlgorithmSettings settings, IReadOnlyList<DimLine> perimeterLines, DimLineContext context)
    {
        if (!settings.RoomsEnabled)
        {
            RoomBoundaryCollector.PrepareRoomGeometry(view, hosts, context);
        }

        RunLines collected = settings.RoomsEnabled
            ? DimensionRunProfile.MeasureDuration(
                "Room bounds",
                () => RoomBoundaryCollector.CollectBoundaryLines(
                    RoomBoundaryCollector.GetRoomsOnLevel(view), view, hosts,
                    [.. settings.GetStepsInGroup(StageGroup.Room)], [.. perimeterLines], context))
            : new RunLines([], [.. perimeterLines]);

        return new RunLines(Score(collected.Rooms, context), Score(collected.Perimeter, context));
    }

    /// <summary>Plan stages after duplicate selection (Extend on room lines, then CrossMerge), then Id attachment; returns scored lines.</summary>
    public static RunLines MergeAcrossPlan(
        PlanHostSnapshot hosts, DimensionAlgorithmSettings settings, RunLines input, DimLineContext context)
    {
        List<DimLine> lines = input.Rooms;
        List<DimLine> perimeter = input.Perimeter;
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
                    DimStep.Extend => (RoomLineWallExtender.ExtendLinesToWallsAndGrids(
                        lines, RoomHoleTargetCollector.CollectGridAxes(context.View, hosts.CutElevation), context), perimeter),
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
        LogBoundIdsChangedByAttach(lines, roomLines);
        return new RunLines(Score(roomLines, context), Score(perimeter, context));
    }

    // Attach re-filters the ids of perpendicular-only lines, but EnsureScored keeps their Score. ResolveBoundarySources has already filtered them, so the expected count is 0; a nonzero count means stage 13 reads stale scores.
    private static void LogBoundIdsChangedByAttach(IReadOnlyList<DimLine> before, IReadOnlyList<DimLine> after)
    {
        int changed = 0;
        for (int i = 0; i < before.Count; i++)
        {
            if (before[i].Score is not null
                && !RoomLineDimensionIdCollector.CollectBoundElementIds(before[i]).SequenceEqual(RoomLineDimensionIdCollector.CollectBoundElementIds(after[i])))
            {
                changed++;
            }
        }

        if (changed > 0)
        {
            DimLineJournal.LogStageMessage(DimLineStyles.CrossMerge, "attach changed boundary ids on " + changed + " of " + before.Count + " scored lines; scores kept");
        }
    }

    private static List<DimLine> Score(IEnumerable<DimLine> lines, DimLineContext context) => [.. lines.Select(context.EnsureScored)];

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
