using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Замер линии: факты для этапа в одном порядке. Один на прогон, строится в RoomBoundaryPipeline.Build.
// wallAxes — оси стен вида (дотягивание, свои стены); gapWalls — стены зазора (толстые, с полутолщиной).
// Свои стены — wallAxes + прямой витраж (полутолщина 0) из gapWalls.
internal sealed class DimLineContext(
    View view,
    DimensionReferenceCounter references,
    IReadOnlyList<PlanWallAxes.Axis> wallAxes,
    IReadOnlyList<PlanWallAxes.Axis> gapWalls,
    TraceIds traceIds)
{
    private ILookup<long, PlanWallAxes.Axis>? _byId;
    private readonly PairTextPacking _packing = new();

    internal View View { get; } = view;

    internal DimensionReferenceCounter References { get; } = references;

    // Номера новых линий: хорды отделки и склейки 08, 10, 11.
    internal TraceIds TraceIds { get; } = traceIds;

    internal IReadOnlyList<PlanWallAxes.Axis> WallAxes { get; } = wallAxes;

    internal IReadOnlyList<PlanWallAxes.Axis> GapWalls { get; } = gapWalls;

    // Контуры всех помещений плана. RoomBoundaryCollector заполняет их до шагов первой комнаты: хвост дотяга находит соседа в любом порядке обработки.
    internal List<RoomOutline> RoomOutlines { get; } = [];

    internal ILookup<long, PlanWallAxes.Axis> Own { get; } = wallAxes
        .Concat(gapWalls.Where(static wall => wall.HalfWidth == 0))
        .ToLookup(static wall => wall.HostId);

    // Любые оси стены по Id (10: только перпендикулярные Id). Строится при первом малом помещении.
    internal ILookup<long, PlanWallAxes.Axis> ById => _byId ??= WallAxes
        .Concat(GapWalls)
        .ToLookup(static wall => wall.HostId);

    // Шаги 09, 10, 11: следующий этап и соседняя пара читают уже эту линию.
    // Оба зазора — по оси.
    // Параллельную стену, принятую после шага 10, снимаем до счёта: он видит те же Id, что дойдут до размера.
    internal DimLine Fresh(DimLine line)
        => Score(Settle(line).WithWallAxisGap(GapWalls));

    // Единственный путь к счёту: все девять коэффициентов считаются вместе, по текущей оси, Id, стенам и подписям.
    internal DimLine Score(DimLine line)
    {
        DimLine scored = References.Scored(line with { OwnWall = RoomMergePair.OwnWallOrNull(line, Own) });
        return FullScore(scored);
    }

    // Полные коэффициенты DimLineScore: базовые шесть ставит References.Scored; Proportion и Length — по стенам
    // с двух сторон и длине линии; TextMargin и DensityRows — по упаковке подписей против препятствий
    // (контуры помещений и запасная граница стен, без живых размерных линий). Снимок упаковки — на линии.
    private DimLine FullScore(DimLine line)
    {
        DimLineScore baseScore = line.Score!.Value;
        int forwardMm = PlanWallAxes.AxisMeanGapMm(line.Span, GapWalls);
        int backwardMm = PlanWallAxes.AxisMeanGapMm(line.Span.Reversed, GapWalls);
        PairTextPacking.Result text = References.Packing(
            line, _packing, () => PlanWallAxes.PackingBoundary(GapWalls, line.BoundaryRawIds), includeForecast: true);
        DimLineScore score = baseScore with
        {
            Proportion = forwardMm == int.MaxValue || backwardMm == int.MaxValue ? 0 : DimLineScore.ProportionShare(forwardMm, backwardMm),
            Length = DimLineScore.LengthShare(UnitManager.FootToWholeMm(line.Length)),
            TextMargin = PairTextPacking.AbsoluteMargin(text),
            DensityRows = text.DensityRows,
        };
        return line with { Score = score, TextPacking = text };
    }

    // После каждого шага плана: дописанные Id — вес и снятие параллельных стен у PerpendicularOnly. Счёт не трогает.
    internal DimLine Settle(DimLine line)
        => line.WithoutParallelWalls(Own).WithBoundaryWeight(View);

    // Выход конвейера: выключенные шаги могли оставить линию без счёта.
    internal DimLine EnsureScored(DimLine line)
        => line.Score is null ? Score(line) : line;
}
