using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryPipeline
{
    // Шаги 04–09 (комната 04–06, план 07–09) — в порядке и с включением из DimensionAlgorithmSettings; выключенный шаг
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
                () => Apply(step.Step, lines, perimeter, wallAxes, holeTargets));
            if (step.Step is DimStep.Extend or DimStep.Opposite or DimStep.CrossMerge)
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

    // Дотяг и слияние трогают периметр и рисуют его на снимке. Отсев и сдвиг — в группе комнаты.
    private static (List<DimLine> Rooms, List<DimLine> Perimeter, bool DrawPerimeter) Apply(
        DimStep step,
        List<DimLine> lines,
        List<DimLine> perimeter,
        IReadOnlyList<RoomHoleGridReach.Axis> wallAxes,
        RoomHoleGridReach.HoleTargets holeTargets)
        => step switch
        {
            DimStep.Extend => (
                RoomLineWallExtender.Extend(lines, wallAxes, holeTargets),
                RoomLineWallExtender.Extend(perimeter, wallAxes, holeTargets),
                true),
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
        // TEMP: диагностика пропажи линии на CrossMerge — удалить после разбора.
        DimLine[] input = [.. lines, .. perimeter];
        List<DimLine> output = RoomLineMerger.Merge(input, walls);
        CommonUtils.Logging.LogManager.ResolveLogger().Write(
            DateTime.Now,
            Microsoft.Extensions.Logging.LogLevel.Information,
            "CrossMergeTrace",
            "in: " + string.Join(" ", input.Select(static l => $"#{l.TraceId}[{l.Weight},{(l.IsPerimeter ? "P" : "R")},{l.Length * 304.8:0}]"))
            + "\nout: " + string.Join(" ", output.Select(static l => $"#{l.TraceId}<-{string.Join("+", l.TraceFrom)}")),
            null);
        foreach (DimLine line in output)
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
