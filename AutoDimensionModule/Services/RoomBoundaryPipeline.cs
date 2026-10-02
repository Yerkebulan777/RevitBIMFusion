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
        var references = new DimensionReferenceCounter(view, geometry);
        List<Room> rooms = RoomBoundaryCollector.GetRoomsOnLevel(view);
        DimStepState[] roomSteps = [.. settings.StepsOf(roomScope: true)];
        List<RoomHoleGridReach.Axis> wallAxes = RoomLineWallExtender.CollectWallAxes(view, hosts.CutElevation);
        var holeTargets = new RoomHoleGridReach.HoleTargets(
            RoomHoleTargetCollector.CollectGridAxes(view, hosts.CutElevation),
            thickWalls);
        (List<DimLine> lines, List<DimLine> perimeter) = DimensionRunProfile.Time(
            "RoomBoundaryPipeline.collect",
            () => RoomBoundaryCollector.CollectBoundaryLines(
                rooms,
                view,
                hosts,
                roomSteps,
                [.. perimeterLines],
                holeTargets));
        List<DimLine> joinSources = lines;

        foreach (DimStepState step in settings.StepsOf(roomScope: false))
        {
            if (!step.Enabled)
            {
                continue;
            }

            (lines, perimeter) = DimensionRunProfile.Time(
                step.Step.ToString(),
                () =>
                {
                    if (step.Step == DimStep.Faces)
                    {
                        geometry.LoadWalls(view.Document, hosts);
                        return (lines, perimeter);
                    }

                    return Apply(step.Step, lines, perimeter, wallAxes, holeTargets, references);
                });
            lines = Weigh(lines, view);
            perimeter = Weigh(perimeter, view);
            DimLineJournal.Snap(DimLineStyles.Of(step.Step), lines, perimeter);
        }

        List<DimLine> roomLines = DimensionRunProfile.Time(
            "RoomLineDimensionIdCollector",
            () => RoomLineDimensionIdCollector.Attach(lines, joinSources, hosts));
        return (roomLines, perimeter);
    }

    // Только дописанные Id. Сдвиг в помещение список не меняет.
    private static List<DimLine> Weigh(List<DimLine> lines, View view)
        => [.. lines.Select(line => line.WithBoundaryWeight(view))];

    // Слияние, вложения и продолжение (08–11) кладут периметр в тот же список. Дотягивание (12) идёт по обоим.
    private static (List<DimLine> Rooms, List<DimLine> Perimeter) Apply(
        DimStep step,
        List<DimLine> lines,
        List<DimLine> perimeter,
        IReadOnlyList<RoomHoleGridReach.Axis> wallAxes,
        RoomHoleGridReach.HoleTargets holeTargets,
        DimensionReferenceCounter references)
        => step switch
        {
            DimStep.Extend => (
                RoomLineWallExtender.Extend(lines, wallAxes, holeTargets),
                RoomLineWallExtender.Extend(perimeter, wallAxes, holeTargets)),
            DimStep.Nested => SplitPerimeter(RoomBoundaryFilter.MergeNested([.. lines, .. perimeter], holeTargets.Walls)),
            DimStep.Continue => SplitPerimeter(RoomBoundaryFilter.MergeContinuations([.. lines, .. perimeter], holeTargets.Walls)),
            DimStep.Opposite => SplitPerimeter(RoomBoundaryFilter.DropOpposite([.. lines, .. perimeter], references, holeTargets.Walls)),
            DimStep.CrossMerge => SplitPerimeter(RoomLineMerger.Merge([.. lines, .. perimeter], holeTargets.Walls)),
            _ => throw new ArgumentOutOfRangeException(nameof(step), step, "Шаг не из группы плана."),
        };

    // Периметр входит в 08, 09, 10 и 11. Линия без помещений остаётся периметром.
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
