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
        // Свои стены склейки и выбора победителя — любая стена вида. Витража в wallAxes нет; у толстых он с полутолщиной 0.
        List<RoomHoleGridReach.Axis> ownWalls = [.. wallAxes, .. thickWalls.Where(static wall => wall.HalfWidth == 0)];
        ILookup<long, RoomHoleGridReach.Axis> ownLookup = ownWalls.ToLookup(static wall => wall.HostId);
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
                holeTargets,
                wallAxes,
                references));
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

                    return Apply(step.Step, lines, perimeter, ownWalls, holeTargets, references, view);
                });
            lines = Weigh(lines, view, ownLookup);
            perimeter = Weigh(perimeter, view, ownLookup);
            DimLineJournal.Snap(DimLineStyles.Of(step.Step), lines, perimeter);
        }

        List<DimLine> roomLines = DimensionRunProfile.Time(
            "RoomLineDimensionIdCollector",
            () => RoomLineDimensionIdCollector.Attach(lines, joinSources, hosts));
        return (roomLines, perimeter);
    }

    // Дописанные Id: вес и, у победителя малого помещения (07), снятие параллельных стен, которые вернула склейка.
    private static List<DimLine> Weigh(List<DimLine> lines, View view, ILookup<long, RoomHoleGridReach.Axis> own)
        => [.. lines.Select(line => (line.PerpendicularOnly
            ? line.WithPerpendicularWallsOnly(raw => own[raw].Select(static axis => axis.Direction))
            : line).WithBoundaryWeight(view))];

    // 10, 11 и 12 кладут периметр в тот же список. Дотягивание (08) — шаг комнаты, до плана.
    private static (List<DimLine> Rooms, List<DimLine> Perimeter) Apply(
        DimStep step,
        List<DimLine> lines,
        List<DimLine> perimeter,
        IReadOnlyList<RoomHoleGridReach.Axis> ownWalls,
        RoomHoleGridReach.HoleTargets holeTargets,
        DimensionReferenceCounter references,
        View view)
        => step switch
        {
            DimStep.Winner => SplitPerimeter(RoomBoundaryFilter.DropOpposite(
                [.. lines, .. perimeter], references, holeTargets.Walls, ownWalls, view)),
            DimStep.LongMerge => SplitPerimeter(RoomLineMerger.MergeLong([.. lines, .. perimeter], holeTargets.Walls, ownWalls, references)),
            DimStep.CrossMerge => SplitPerimeter(RoomLineMerger.Merge([.. lines, .. perimeter], holeTargets.Walls, ownWalls, references)),
            _ => throw new ArgumentOutOfRangeException(nameof(step), step, "Шаг не из группы плана."),
        };

    // Периметр входит в 10, 11 и 12. Линия без помещений остаётся периметром.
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
