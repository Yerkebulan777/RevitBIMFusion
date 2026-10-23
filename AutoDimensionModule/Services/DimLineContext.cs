using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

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

    internal TraceIds TraceIds { get; } = traceIds;

    internal IReadOnlyList<PlanWallAxes.Axis> WallAxes { get; } = wallAxes;

    internal IReadOnlyList<PlanWallAxes.Axis> GapWalls { get; } = gapWalls;

    internal List<RoomOutline> RoomOutlines { get; } = [];

    internal ILookup<long, PlanWallAxes.Axis> Own { get; } = wallAxes
        .Concat(gapWalls.Where(static wall => wall.HalfWidth == 0))
        .ToLookup(static wall => wall.HostId);

    internal ILookup<long, PlanWallAxes.Axis> ById => _byId ??= WallAxes
        .Concat(GapWalls)
        .ToLookup(static wall => wall.HostId);

    internal DimLine PrepareAndScoreLine(DimLine line)
        => RecalculateScore(ResolveBoundarySources(line).WithWallAxisGap(GapWalls));

    internal DimLine RecalculateScore(DimLine line)
    {
        DimLine scored = References.MeasureAndScoreLine(line with { OwnWall = RoomMergePair.FindFarthestOwnWallGap(line, Own) });
        return AddTextAndGapScores(scored);
    }

    private DimLine AddTextAndGapScores(DimLine line)
    {
        DimLineScore baseScore = line.Score!.Value;
        int forwardMm = PlanWallAxes.MeasureMeanAxisGapMm(line.Span, GapWalls);
        int backwardMm = PlanWallAxes.MeasureMeanAxisGapMm(line.Span.Reversed, GapWalls);
        PairTextPacking.Result text = References.EvaluateTextPacking(
            line, _packing, () => PlanWallAxes.BuildPackingBoundary(GapWalls, line.BoundaryRawIds), includeForecast: true);
        DimLineScore score = baseScore with
        {
            Proportion = forwardMm == int.MaxValue || backwardMm == int.MaxValue ? 0 : DimLineScore.ProportionShare(forwardMm, backwardMm),
            Length = DimLineScore.LengthShare(UnitManager.FootToWholeMm(line.Length)),
            TextMargin = PairTextPacking.CalculateAbsoluteMargin(text),
            DensityRows = text.DensityRows,
        };
        return line with { Score = score, TextPacking = text };
    }

    internal DimLine ResolveBoundarySources(DimLine line)
        => line.WithoutParallelWalls(Own).WithBoundaryWeight(View);

    internal DimLine EnsureScored(DimLine line)
        => line.Score is null ? RecalculateScore(line) : line;
}
