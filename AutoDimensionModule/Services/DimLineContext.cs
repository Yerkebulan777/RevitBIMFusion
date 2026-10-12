using Autodesk.Revit.DB;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

// Замер линии: факты для этапа в одном порядке. Один на прогон, строится в RoomBoundaryPipeline.Build.
// wallAxes — оси стен вида (дотягивание, свои стены); gapWalls — стены зазора (толстые, с полутолщиной).
// Свои стены — wallAxes + прямой витраж (полутолщина 0) из gapWalls.
internal sealed class DimLineContext(
    View view,
    DimensionReferenceCounter references,
    IReadOnlyList<RoomHoleGridReach.Axis> wallAxes,
    IReadOnlyList<RoomHoleGridReach.Axis> gapWalls)
{
    private ILookup<long, RoomHoleGridReach.Axis>? _byId;

    internal View View { get; } = view;

    internal DimensionReferenceCounter References { get; } = references;

    internal IReadOnlyList<RoomHoleGridReach.Axis> WallAxes { get; } = wallAxes;

    internal IReadOnlyList<RoomHoleGridReach.Axis> GapWalls { get; } = gapWalls;

    internal ILookup<long, RoomHoleGridReach.Axis> Own { get; } = wallAxes
        .Concat(gapWalls.Where(static wall => wall.HalfWidth == 0))
        .ToLookup(static wall => wall.HostId);

    // Любые оси стены по Id (07: только перпендикулярные Id). Строится при первом малом помещении.
    internal ILookup<long, RoomHoleGridReach.Axis> ById => _byId ??= WallAxes
        .Concat(GapWalls)
        .ToLookup(static wall => wall.HostId);

    // Шаги 07, 11 и 12: следующий этап читает уже эту линию. Склейка сюда не входит.
    // В счёте вес — доля склейки, если она задана, иначе вес по текущим Id. Оба зазора и свои стены — по оси.
    // Параллельную стену, принятую после шага 07, снимаем до счёта: он видит те же Id, что дойдут до размера.
    internal DimLine Fresh(DimLine line)
        => References.Scored(Settle(line).WithWallAxisGap(GapWalls).WithOwnWallMean(Own));

    // Склейка 09 и 10: зазоры, свои стены и счёт без снятия стен и веса — их делает Settle после этапа.
    internal DimLine Rescore(DimLine line)
        => References.Scored(line.WithWallAxisGap(GapWalls).WithOwnWallMean(Own));

    // После каждого шага плана: дописанные Id — вес и снятие параллельных стен у PerpendicularOnly. Счёт не трогает.
    internal DimLine Settle(DimLine line)
        => line.WithoutParallelWalls(Own).WithBoundaryWeight(View);

    // Выход конвейера: выключенные шаги могли оставить линию без счёта.
    internal DimLine EnsureScored(DimLine line)
        => line.Score is null ? References.Scored(line) : line;
}
