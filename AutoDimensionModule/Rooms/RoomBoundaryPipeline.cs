using Autodesk.Revit.DB;
using AutoDimensionModule.Dimensions;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Pipeline;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Settings;
using AutoDimensionModule.Walls;

namespace AutoDimensionModule.Rooms;

internal static class RoomBoundaryPipeline
{
    /// <summary>Builds and scores room lines, then uses the final room Ids for duplicate selection in DimStep.SmallRoom.</summary>
    public static RunLines BuildAndSelectLines(
        ViewPlan view, PlanHostSnapshot hosts, DimensionAlgorithmSettings settings, List<DimLine> perimeterLines,
        PlanLineDimensioner.GeometryCache geometry, DimensionRunContext context)
    {
        DimLineContext scoring = context.Scoring;
        RunLines collected;
        if (!settings.RoomsEnabled)
        {
            RoomBoundaryCollector.PrepareRoomGeometry(view, hosts, scoring);
            collected = new RunLines([], Score(perimeterLines, scoring));
        }
        else
        {
            collected = DimensionRunProfile.MeasureDuration(
                "Room bounds",
                () => RoomBoundaryCollector.CollectBoundaryLines(
                    RoomBoundaryCollector.GetRoomsOnLevel(view), view, hosts, perimeterLines, scoring));
        }

        if (collected.IsEmpty || !settings.IsEnabled(DimStep.SmallRoom))
        {
            return collected;
        }

        RunLines selected = collected;
        if (settings.LineSelectionEnabled)
        {
            RunLines input = settings.RoomsEnabled
                ? collected
                : collected with { Perimeter = scoring.RefreshCrowding(collected.Perimeter) };
            selected = DimensionRunProfile.MeasureDuration(
                DimensionSettingsCatalog.GetStage(DimStep.SmallRoom).Title,
                () => DuplicateLineSelection.Select(view, input, geometry, hosts, context.Run, context.Faces, scoring));
        }

        DimLineJournal.CaptureSnapshot(DimLineStyles.SmallRoom, selected.Rooms, selected.Perimeter);
        return selected;
    }

    /// <summary>Plan stages after duplicate selection (Extend on room lines, then CrossMerge), then Id attachment; returns scored lines.
    /// Attach re-filters boundary ids of perpendicular-only lines; a line whose ids changed drops its Score (DimLine mutators reset it),
    /// so EnsureScored below re-scores exactly the lines the attachment touched.</summary>
    public static RunLines MergeAcrossPlan(
        PlanHostSnapshot hosts, DimensionAlgorithmSettings settings, RunLines input, DimLineContext context)
    {
        List<DimLine> lines = input.Rooms;
        List<DimLine> perimeter = input.Perimeter;
        foreach (DimStep step in DimensionSettingsCatalog.PlanSteps)
        {
            if (!settings.IsEnabled(step))
            {
                continue;
            }

            (lines, perimeter) = DimensionRunProfile.MeasureDuration(
                DimensionSettingsCatalog.GetStage(step).Title,
                () => step switch
                {
                    DimStep.Extend => new RunLines(RoomLineWallExtender.ExtendLinesToWallsAndGrids(
                        lines, RoomHoleTargetCollector.CollectGridAxes(context.View, hosts.CutElevation), context), perimeter),
                    DimStep.CrossMerge => RunLines.FromLines(RoomLineMerger.MergeAcrossRooms([.. lines, .. perimeter], context)),
                    _ => throw new ArgumentOutOfRangeException(nameof(settings), step, "Шаг не из группы плана."),
                });
            lines = [.. lines.Select(context.ResolveBoundarySources)];
            perimeter = [.. perimeter.Select(context.ResolveBoundarySources)];
            DimLineJournal.CaptureSnapshot(DimLineStyles.GetLayerName(step), lines, perimeter);
        }

        List<DimLine> roomLines = DimensionRunProfile.MeasureDuration(
            "Faces to lines",
            () => RoomLineDimensionIdCollector.AttachNearbyElementIds(lines, hosts));
        return new RunLines(Score(roomLines, context), Score(perimeter, context));
    }

    private static List<DimLine> Score(IEnumerable<DimLine> lines, DimLineContext context) => [.. lines.Select(context.EnsureScored)];
}
