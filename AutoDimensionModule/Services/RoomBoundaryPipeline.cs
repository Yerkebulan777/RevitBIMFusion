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
        IReadOnlyList<RoomHoleGridReach.Axis> thickWalls)
    {
        var references = new DimensionReferenceCounter(view, geometry, hosts);
        List<Room> rooms = RoomBoundaryCollector.GetRoomsOnLevel(view);
        DimStepState[] roomSteps = [.. settings.StepsOf(roomScope: true)];
        List<RoomHoleGridReach.Axis> wallAxes = RoomLineWallExtender.CollectWallAxes(view, hosts.CutElevation);
        // Свои стены склейки и выбора победителя — любая стена вида. Витража в wallAxes нет; у толстых он с полутолщиной 0.
        var context = new DimLineContext(view, references, wallAxes, thickWalls);
        List<RoomHoleGridReach.Axis> grids = RoomHoleTargetCollector.CollectGridAxes(view, hosts.CutElevation);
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

        foreach (DimStepState step in settings.StepsOf(roomScope: false))
        {
            if (!step.Enabled)
            {
                continue;
            }

            (lines, perimeter) = DimensionRunProfile.Time(
                DimensionSettingsCatalog.Title(step.Step),
                () =>
                {
                    if (step.Step == DimStep.Faces)
                    {
                        geometry.LoadWalls(view.Document, hosts);
                        return (lines, perimeter);
                    }

                    return Apply(step.Step, lines, perimeter, grids, context);
                });
            lines = [.. lines.Select(context.Settle)];
            perimeter = [.. perimeter.Select(context.Settle)];
            DimLineJournal.Snap(DimLineStyles.Of(step.Step), lines, perimeter);
        }

        List<DimLine> roomLines = DimensionRunProfile.Time(
            "Привязка граней к линиям",
            () => RoomLineDimensionIdCollector.Attach(lines, joinSources, hosts));
        // На выходе конвейера счёт есть у каждой линии: 13 и размеры его читают.
        return ([.. roomLines.Select(context.EnsureScored)], [.. perimeter.Select(context.EnsureScored)]);
    }

    // 09, 10 и 12 кладут периметр в тот же список. Дотягивание (11) тянет только линии помещений, периметр проходит мимо.
    private static (List<DimLine> Rooms, List<DimLine> Perimeter) Apply(
        DimStep step,
        List<DimLine> lines,
        List<DimLine> perimeter,
        IReadOnlyList<RoomHoleGridReach.Axis> grids,
        DimLineContext context)
        => step switch
        {
            DimStep.Winner => SplitPerimeter(RoomBoundaryFilter.DropOpposite([.. lines, .. perimeter], context)),
            DimStep.LongMerge => SplitPerimeter(RoomLineMerger.MergeLong([.. lines, .. perimeter], context)),
            DimStep.CrossMerge => SplitPerimeter(RoomLineMerger.Merge([.. lines, .. perimeter], context)),
            DimStep.Extend => (RoomLineWallExtender.Extend(lines, grids, context), perimeter),
            _ => throw new ArgumentOutOfRangeException(nameof(step), step, "Шаг не из группы плана."),
        };

    // Периметр входит в 09, 10 и 12. Линия без помещений остаётся периметром.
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
