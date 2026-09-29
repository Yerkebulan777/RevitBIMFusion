using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryPipeline
{
    // Шаги 04–09 — в порядке и с включением из DimensionAlgorithmSettings; выключенный шаг
    // пропускается без снимка. Id привязывается всегда последним.
    public static (List<DimLine> Rooms, List<DimLine> Perimeter) Build(
        ViewPlan view,
        PlanHostSnapshot hosts,
        DimensionAlgorithmSettings settings,
        IReadOnlyList<DimLine> perimeterLines)
    {
        List<Room> rooms = RoomBoundaryCollector.GetRoomsOnLevel(view);
        DimStepState[] roomSteps = [.. settings.StepsOf(roomScope: true)];
        List<RoomHoleGridReach.Axis> wallAxes = RoomLineWallExtender.CollectWallAxes(view, hosts.CutElevation);
        var holeTargets = new RoomHoleGridReach.HoleTargets(
            RoomHoleTargetCollector.CollectGridAxes(view, hosts.CutElevation),
            RoomHoleTargetCollector.CollectThickWallAxes(view, hosts.CutElevation));
        (List<DimLine> lines, List<DimLine> perimeter) = DimensionRunProfile.Time(
            "RoomBoundaryPipeline.collect",
            () => RoomBoundaryCollector.CollectBoundaryLines(
                rooms,
                view,
                hosts,
                roomSteps,
                [.. perimeterLines],
                wallAxes,
                holeTargets));
        List<DimLine> joinSources = lines;

        foreach (DimStepState step in settings.StepsOf(roomScope: false))
        {
            if (!step.Enabled)
            {
                continue;
            }

            (lines, perimeter, bool drawPerimeter) = DimensionRunProfile.Time(
                step.Step.ToString(),
                () => Apply(step.Step, lines, perimeter, holeTargets));
            if (step.Step is DimStep.Opposite or DimStep.CrossMerge)
            {
                lines = Weigh(lines, view);
                if (drawPerimeter)
                {
                    perimeter = Weigh(perimeter, view);
                }
            }

            DimLineJournal.Snap(
                DimLineStyles.Of(step.Step),
                drawPerimeter ? [.. lines, .. perimeter] : lines);
        }

        List<DimLine> roomLines = DimensionRunProfile.Time(
            "RoomLineDimensionIdCollector",
            () => RoomLineDimensionIdCollector.Attach(lines, joinSources, hosts));
        return (Weigh(roomLines, view), perimeter);
    }

    // Вес — лучший по BoundaryElementId, которые шаг только что дописал. Сдвиг список не меняет.
    private static List<DimLine> Weigh(List<DimLine> lines, View view)
        => [.. lines.Select(line => line.WithBoundaryWeight(view))];

    // Слияние трогает периметр и рисует его на снимке. Отсев и дотяг — в группе комнаты.
    private static (List<DimLine> Rooms, List<DimLine> Perimeter, bool DrawPerimeter) Apply(
        DimStep step,
        List<DimLine> lines,
        List<DimLine> perimeter,
        RoomHoleGridReach.HoleTargets holeTargets)
        => step switch
        {
            DimStep.Offset => (RoomOffsetLineBuilder.ApplyOffset(lines, holeTargets.Walls), perimeter, false),
            DimStep.Opposite => (RoomBoundaryFilter.DropOpposite(lines, holeTargets.Walls), perimeter, false),
            DimStep.CrossMerge => MergeWithPerimeter(lines, perimeter, holeTargets.Walls),
            _ => throw new ArgumentOutOfRangeException(nameof(step), step, "Шаг не из группы плана."),
        };

    // Периметр входит в ту же склейку. Линия без сегментов комнаты остаётся периметром.
    private static (List<DimLine> Rooms, List<DimLine> Perimeter, bool DrawPerimeter) MergeWithPerimeter(
        List<DimLine> lines,
        List<DimLine> perimeter,
        IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        var rooms = new List<DimLine>();
        var keptPerimeter = new List<DimLine>();
        foreach (DimLine line in RoomLineMerger.Merge([.. lines, .. perimeter], walls))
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

        return (rooms, keptPerimeter, true);
    }
}
