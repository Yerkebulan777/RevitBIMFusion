using Autodesk.Revit.DB;
using AutoDimensionModule.Models;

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

    internal View View { get; } = view;

    internal DimensionReferenceCounter References { get; } = references;

    // Номера новых линий: хорды отделки и склейки 07, 09, 10.
    internal TraceIds TraceIds { get; } = traceIds;

    internal IReadOnlyList<PlanWallAxes.Axis> WallAxes { get; } = wallAxes;

    internal IReadOnlyList<PlanWallAxes.Axis> GapWalls { get; } = gapWalls;

    // Контуры всех помещений плана. RoomBoundaryCollector заполняет их до шагов первой комнаты: хвост дотяга находит соседа в любом порядке обработки.
    internal List<RoomOutline> RoomOutlines { get; } = [];

    internal ILookup<long, PlanWallAxes.Axis> Own { get; } = wallAxes
        .Concat(gapWalls.Where(static wall => wall.HalfWidth == 0))
        .ToLookup(static wall => wall.HostId);

    // Любые оси стены по Id (09: только перпендикулярные Id). Строится при первом малом помещении.
    internal ILookup<long, PlanWallAxes.Axis> ById => _byId ??= WallAxes
        .Concat(GapWalls)
        .ToLookup(static wall => wall.HostId);

    // Шаги 08, 09, 10: следующий этап и соседняя пара читают уже эту линию.
    // Оба зазора — по оси.
    // Параллельную стену, принятую после шага 09, снимаем до счёта: он видит те же Id, что дойдут до размера.
    internal DimLine Fresh(DimLine line)
        => References.Scored(Settle(line).WithWallAxisGap(GapWalls));

    // После каждого шага плана: дописанные Id — вес и снятие параллельных стен у PerpendicularOnly. Счёт не трогает.
    internal DimLine Settle(DimLine line)
        => line.WithoutParallelWalls(Own).WithBoundaryWeight(View);

    // Выход конвейера: выключенные шаги могли оставить линию без счёта.
    internal DimLine EnsureScored(DimLine line)
        => line.Score is null ? References.Scored(line) : line;
}
