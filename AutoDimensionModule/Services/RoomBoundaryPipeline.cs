using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryPipeline
{
    // Шаги 04–09 (комната 04–06, план 07–09) — в порядке и с включением из DimensionAlgorithmSettings; выключенный шаг
    // пропускается без снимка. Затем привязка Id и всегда последним — 10 Вложенные, прямо перед размерами.
    public static (List<DimLine> Rooms, List<DimLine> Perimeter) Build(
        ViewPlan view,
        PlanHostSnapshot hosts,
        DimensionAlgorithmSettings settings,
        IReadOnlyList<DimLine> perimeterLines,
        PlanLineDimensioner.GeometryCache geometry)
    {
        var references = new DimensionReferenceCounter(view, geometry);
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

            bool drawPerimeter = step.Step is DimStep.Extend or DimStep.CrossMerge;
            (lines, perimeter) = DimensionRunProfile.Time(
                step.Step.ToString(),
                () => Apply(step.Step, lines, perimeter, wallAxes, holeTargets, references));
            if (step.Step is DimStep.Extend or DimStep.CrossMerge or DimStep.Opposite)
            {
                lines = Weigh(lines, view);
                if (drawPerimeter)
                {
                    perimeter = Weigh(perimeter, view);
                }
            }

            DimLineJournal.Snap(DimLineStyles.Of(step.Step), lines, drawPerimeter ? perimeter : null);
        }

        List<DimLine> roomLines = DimensionRunProfile.Time(
            "RoomLineDimensionIdCollector",
            () => RoomLineDimensionIdCollector.Attach(lines, joinSources, hosts));
        (roomLines, perimeter) = DimensionRunProfile.Time(
            DimStep.Nested.ToString(),
            () => SplitPerimeter(RoomBoundaryFilter.MergeNested([.. roomLines, .. perimeter], holeTargets.Walls)));
        roomLines = Weigh(roomLines, view);
        perimeter = Weigh(perimeter, view);
        DimLineJournal.Snap(DimLineStyles.Nested, roomLines, perimeter);
        return (roomLines, perimeter);
    }

    // Вес — лучший по BoundaryElementId, которые шаг только что дописал. Сдвиг список не меняет.
    private static List<DimLine> Weigh(List<DimLine> lines, View view)
        => [.. lines.Select(line => line.WithBoundaryWeight(view))];

    // Дотяг и слияние трогают периметр и рисуют его на снимке. Отсев и сдвиг — в группе комнаты.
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
            DimStep.Opposite => (RoomBoundaryFilter.DropOpposite(lines, holeTargets.Walls, references), perimeter),
            DimStep.CrossMerge => SplitPerimeter(RoomLineMerger.Merge([.. lines, .. perimeter], holeTargets.Walls)),
            _ => throw new ArgumentOutOfRangeException(nameof(step), step, "Шаг не из группы плана."),
        };

    // Периметр входит в склейку 08 и во Вложенные 10. Линия без сегментов комнаты остаётся периметром.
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
