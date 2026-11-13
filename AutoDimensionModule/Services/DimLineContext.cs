using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// One fixed view snapshot: retained reference indices determine all factors except neighbours.
internal sealed class RetainedLineScoreCache
{
    private readonly Dictionary<(int Chain, string References), DimLine> _measurements = [];
    private readonly Dictionary<(int Chain, string References), DimLineCrowding.PreparedLine> _crowding = [];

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

    internal DimLine? GetOrMeasure(int chain, IReadOnlyList<int> references, Func<DimLine?> measure)
    {
        var key = (chain, string.Join(",", references));
        if (_measurements.TryGetValue(key, out DimLine? completed))
        {
            Reused++;
            return completed;
        }

        if (measure() is not DimLine created)
        {
            return null;
        }

        _measurements.Add(key, created);
        return created;
    }

    internal DimLine CompleteCrowding(int chain, IReadOnlyList<int> references, DimLine completed, IReadOnlyList<DimLine> neighbours, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        var key = (chain, string.Join(",", references));
        if (!_crowding.TryGetValue(key, out DimLineCrowding.PreparedLine prepared))
        {
            prepared = DimLineCrowding.Prepare(completed, walls);
            _crowding.Add(key, prepared);
        }

        return DimLineCrowding.RecalculateCrowdingAndCrossings(prepared, neighbours);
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
    private readonly record struct SpanKey(double Dx, double Dy, double Nx, double Ny, double AlongMin, double AlongMax, double PerpOffset);

    private ILookup<long, PlanWallAxes.Axis>? _byId;
    private readonly PairTextPacking _packing = new();
    private readonly Dictionary<(SpanKey Span, bool Score), int> _axisGapCache = [];

    internal View View { get; } = view;

    internal DimensionReferenceCounter References { get; } = references;

    internal TraceIds TraceIds { get; } = traceIds;

    internal IReadOnlyList<PlanWallAxes.Axis> WallAxes { get; } = wallAxes;

    internal IReadOnlyList<PlanWallAxes.Axis> GapWalls { get; } = gapWalls;

    internal IReadOnlyList<PlanWallAxes.Axis> ShiftObstacles { get; init; } = gapWalls;

    /// <summary>Thick walls plus column faces: obstacles for the score Gap, Proportion and Crowding; columns never count for axes or shifts.</summary>
    internal IReadOnlyList<PlanWallAxes.Axis> GapObstacles { get; init; } = gapWalls;

    internal List<RoomOutline> RoomOutlines { get; } = [];

    internal ILookup<long, PlanWallAxes.Axis> Own { get; } = wallAxes
        .Concat(gapWalls.Where(static wall => wall.HalfWidth == 0))
        .ToLookup(static wall => wall.HostId);

    internal ILookup<long, PlanWallAxes.Axis> ById => _byId ??= WallAxes
        .Concat(GapWalls)
        .ToLookup(static wall => wall.HostId);

    internal int MeasureGapMm(RoomLineCornerJoin.AxisSpan span) => MeasureCachedGapMm(span, score: true);

    // Score-only obstacles (cross walls, columns) never reach WallAxisGapMm: it orders creation and the front gap.
    private int MeasureCachedGapMm(RoomLineCornerJoin.AxisSpan span, bool score)
    {
        var key = (new SpanKey(span.Direction.X, span.Direction.Y, span.ShiftNormal.X, span.ShiftNormal.Y, span.AlongMin, span.AlongMax, span.PerpOffset), score);
        if (!_axisGapCache.TryGetValue(key, out int gapMm))
        {
            gapMm = score ? PlanWallAxes.MeasureScoreGapMm(span, GapObstacles) : PlanWallAxes.MeasureMeanAxisGapMm(span, GapWalls);
            _axisGapCache.Add(key, gapMm);
        }

        return gapMm;
    }

    internal DimLine WithWallAxisGap(DimLine line)
    {
        int gapMm = MeasureGapMm(line.Span);
        return line with
        {
            WallAxisGapMm = MeasureCachedGapMm(line.Span, score: false),
            ScoreGapMm = line.NoShift ? MeanOfBothSides(gapMm, MeasureGapMm(line.Span.Reversed)) : gapMm,
        };
    }

    // A line without a shift can take its text to either side, so Gap is the mean depth of both; an open side counts as the cap.
    private static int MeanOfBothSides(int forwardMm, int backwardMm)
        => forwardMm == int.MaxValue && backwardMm == int.MaxValue
            ? int.MaxValue
            : (int)Math.Round((Math.Min(forwardMm, PlanWallAxes.MeanGapCapMm) + Math.Min(backwardMm, PlanWallAxes.MeanGapCapMm)) / 2.0, MidpointRounding.AwayFromZero);

    internal DimLine PrepareAndScoreLine(DimLine line)
        => RecalculateScore(WithWallAxisGap(ResolveBoundarySources(line)));

    // Stage 12 score: no text packing; Area, StepDensity and Crowding are not counted. The merge rescores its final lines in full.
    internal DimLine PrepareAndScoreMergedLine(DimLine line)
    {
        DimLine measured = References.MeasureAndScoreLine(WithWallAxisGap(ResolveBoundarySources(line)), forMerge: true);
        double? ownWall = RoomMergePair.FindFarthestOwnWallGap(measured, Own);
        return measured with
        {
            OwnWall = ownWall,
            Score = CalculatePositionScore(measured.Score!.Value with { OwnWall = ownWall }, measured),
        };
    }

    internal DimLineScore CalculateMergeScoreUpperBound(DimLine line)
    {
        DimLine prepared = WithWallAxisGap(line.WithoutParallelWalls(Own));
        DimLineScore cheap = CalculatePositionScore(prepared.WithScore([], 0, forMerge: true).Score!.Value, prepared);
        // Collision and MeanDensity stay optimistic (+1); Mass is optimistic too (weight share +1): the merged line re-resolves its weight after the merge.
        return cheap with
        {
            OwnWall = RoomMergePair.FindFarthestOwnWallGap(prepared, Own),
            CollisionCount = 0,
            LineCrossings = 0,
            Mass = DimLineScore.MassShareBound(UnitManager.FootToWholeMm(prepared.Length)),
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
        PairTextPacking.Result text = References.EvaluateTextPacking(line, _packing);

        DimLineScore score = baseScore with { DensityRows = text.DensityRows };
        return line with { Score = score };
    }

    private DimLineScore CalculatePositionScore(DimLineScore score, DimLine line)
    {
        int forwardMm = MeasureGapMm(line.Span);
        int backwardMm = MeasureGapMm(line.Span.Reversed);
        return score with
        {
            Proportion = forwardMm == int.MaxValue || backwardMm == int.MaxValue ? 0 : DimLineScore.ProportionShare(forwardMm, backwardMm),
            Mass = DimLineScore.MassShare(UnitManager.FootToWholeMm(line.Length), line.Weight),
        };
    }

    internal DimLine ResolveBoundarySources(DimLine line)
        => line.WithoutParallelWalls(Own).WithBoundaryWeight(View);

    internal DimLine EnsureScored(DimLine line)
        => line.Score is null ? RecalculateScore(WithWallAxisGap(line)) : line;
}
