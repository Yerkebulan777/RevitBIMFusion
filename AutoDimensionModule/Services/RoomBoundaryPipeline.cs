using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryPipeline
{
    // Выключенный шаг пропускается без снимка. Id — после последнего шага плана.
    public static (List<DimLine> Rooms, List<DimLine> Perimeter) Build(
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
        DimStepState[] roomSteps = [.. settings.StepsOf(StageGroup.Room)];
        List<PlanWallAxes.Axis> wallAxes = RoomLineWallExtender.CollectWallAxes(view, hosts.CutElevation);
        var context = new DimLineContext(view, references, wallAxes, thickWalls, traceIds);
        (List<DimLine> lines, List<DimLine> perimeter) = DimensionRunProfile.Time(
            "Границы помещений",
            () => RoomBoundaryCollector.CollectBoundaryLines(
                rooms,
                view,
                hosts,
                roomSteps,
                [.. perimeterLines],
                context));
        List<DimLine> joinSources = lines;

        foreach (DimStepState step in settings.StepsOf(StageGroup.Plan))
        {
            if (!step.Enabled)
            {
                continue;
            }

            (lines, perimeter) = DimensionRunProfile.Time(
                DimensionSettingsCatalog.Title(step.Step),
                () => step.Step switch
                {
                    DimStep.CrossMerge => SplitPerimeter(RoomLineMerger.Merge([.. lines, .. perimeter], context)),
                    // Повтор 08 на линиях помещений; периметр не тянется.
                    DimStep.ExtendAfterMerge => (RoomLineWallExtender.Extend(lines, RoomHoleTargetCollector.CollectGridAxes(view, hosts.CutElevation), context), perimeter),
                    _ => throw new ArgumentOutOfRangeException(nameof(settings), step, "Шаг не из группы плана."),
                });
            lines = [.. lines.Select(context.Settle)];
            perimeter = [.. perimeter.Select(context.Settle)];
            DimLineJournal.Snap(DimLineStyles.Of(step.Step), lines, perimeter);
        }

        List<DimLine> roomLines = DimensionRunProfile.Time(
            "Привязка граней к линиям",
            () => RoomLineDimensionIdCollector.Attach(lines, joinSources, hosts));
        // На выходе конвейера счёт есть у каждой линии: отбор граней и размеры его читают.
        return ([.. roomLines.Select(context.EnsureScored)], [.. perimeter.Select(context.EnsureScored)]);
    }

    // Периметр входит в 10 и 11. Линия без помещений остаётся периметром.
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
