using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// One fixed view snapshot: retained reference indices determine all factors except neighbours.
internal sealed class RetainedLineScoreCache
{
    private readonly Dictionary<(int Chain, string References), DimLine> _measurements = [];

    internal int Full => _measurements.Count;
    internal int Reused { get; private set; }

    internal DimLine Score(int chain, IReadOnlyList<int> references, Func<DimLine> measure, Func<DimLine, DimLine> completeNeighbours)
    {
        var key = (chain, string.Join(",", references));
        if (!_measurements.TryGetValue(key, out DimLine? completed))
        {
            completed = measure();
            _measurements.Add(key, completed);
        }
        else
        {
            Reused++;
        }

        return completeNeighbours(completed);
    }
}

// Piece order is part of the key because it is also the actual label/creation order.
internal sealed class RetainedPlanQualityCache
{
    private readonly Dictionary<string, PlanKey?> _plans = [];

    internal int Full => _plans.Count;
    internal int Reused { get; private set; }

    internal PlanKey? Evaluate(IReadOnlyList<ReferenceLedger.LedgerPiece> pieces, Func<PlanKey?> evaluate)
    {
        string key = string.Join(";", pieces.Select(static piece => piece.Chain + ":" + string.Join(",", piece.References)));
        if (_plans.TryGetValue(key, out PlanKey? known))
        {
            Reused++;
            return known;
        }

        PlanKey? result = evaluate();
        _plans.Add(key, result);
        return result;
    }
}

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

    internal IReadOnlyList<PlanWallAxes.Axis> ShiftObstacles { get; init; } = gapWalls;

    internal List<RoomOutline> RoomOutlines { get; } = [];

    internal ILookup<long, PlanWallAxes.Axis> Own { get; } = wallAxes
        .Concat(gapWalls.Where(static wall => wall.HalfWidth == 0))
        .ToLookup(static wall => wall.HostId);

    internal ILookup<long, PlanWallAxes.Axis> ById => _byId ??= WallAxes
        .Concat(GapWalls)
        .ToLookup(static wall => wall.HostId);

    internal DimLine PrepareAndScoreLine(DimLine line)
        => RecalculateScore(ResolveBoundarySources(line).WithWallAxisGap(GapWalls));

    internal DimLineScore CalculateMergeScoreUpperBound(DimLine line)
    {
        DimLine prepared = line.WithoutParallelWalls(Own).WithWallAxisGap(GapWalls);
        DimLineScore cheap = CalculatePositionScore(prepared.WithScore([], 0).Score!.Value, prepared);
        // Density, Collision and TextMargin are at most 1; the subtracted Crowding is at least 0.
        return cheap with
        {
            OwnWall = RoomMergePair.FindFarthestOwnWallGap(prepared, Own),
            DensityStepMm = double.PositiveInfinity,
            CrowdedCount = 0,
            CollisionCount = 0,
            LineCrossings = 0,
            Crowding = 0,
            TextMargin = 1,
        };
    }

    internal DimLine RecalculateScore(DimLine line)
        => CompleteMeasuredScore(References.MeasureAndScoreLine(line));

    internal DimLine CompleteMeasuredScore(DimLine measured)
    {
        double? ownWall = RoomMergePair.FindFarthestOwnWallGap(measured, Own);
        DimLineScore score = measured.Score!.Value with { OwnWall = ownWall };
        return AddTextAndGapScores(measured with { OwnWall = ownWall, Score = score });
    }

    private DimLine AddTextAndGapScores(DimLine line)
    {
        DimLineScore baseScore = CalculatePositionScore(line.Score!.Value, line);
        PairTextPacking.Result text = References.EvaluateTextPacking(
            line, _packing, () => PlanWallAxes.BuildPackingBoundary(GapWalls, line.BoundaryRawIds));
        DimLineScore score = baseScore with
        {
            TextMargin = PairTextPacking.CalculateAbsoluteMargin(text),
            DensityRows = text.DensityRows,
        };
        return line with { Score = score, TextPacking = text };
    }

    private DimLineScore CalculatePositionScore(DimLineScore score, DimLine line)
    {
        int forwardMm = PlanWallAxes.MeasureMeanAxisGapMm(line.Span, GapWalls);
        int backwardMm = PlanWallAxes.MeasureMeanAxisGapMm(line.Span.Reversed, GapWalls);
        return score with
        {
            Proportion = forwardMm == int.MaxValue || backwardMm == int.MaxValue ? 0 : DimLineScore.ProportionShare(forwardMm, backwardMm),
            Length = DimLineScore.LengthShare(UnitManager.FootToWholeMm(line.Length)),
        };
    }

    internal DimLine ResolveBoundarySources(DimLine line)
        => line.WithoutParallelWalls(Own).WithBoundaryWeight(View);

    internal DimLine EnsureScored(DimLine line)
        => line.Score is null ? RecalculateScore(line) : line;
}
