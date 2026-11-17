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
    IDimLineMeasurer measurer,
    IReadOnlyList<PlanWallAxes.Axis> wallAxes,
    IReadOnlyList<PlanWallAxes.Axis> gapWalls,
    TraceIds traceIds)
{
    private readonly record struct SpanKey(double Dx, double Dy, double Nx, double Ny, double AlongMin, double AlongMax, double PerpOffset);

    private ILookup<long, PlanWallAxes.Axis>? _byId;
    private readonly PairTextPacking _packing = new();
    private readonly Dictionary<(SpanKey Span, bool Score), int> _axisGapCache = [];

    internal View View { get; } = view;

    private IDimLineMeasurer Measurer { get; } = measurer;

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
        return line with
        {
            WallAxisGapMm = MeasureCachedGapMm(line.Span, score: false),
            ScoreGapMm = MeasureGapMm(line.Span),
        };
    }

    internal DimLine PrepareAndScoreLine(DimLine line)
        => RecalculateScore(WithWallAxisGap(ResolveBoundarySources(line)));

    internal DimLineScore CalculateMergeScoreUpperBound(DimLine line)
    {
        DimLine prepared = WithWallAxisGap(line.WithoutParallelWalls(Own));
        // The merge scores its lines in full (DimLineScore.Calculate), so every coefficient the bound does not measure stays optimistic (+1):
        // Collision, MeanDensity (no faces yet), Area, StepDensity, Crowding; Mass is optimistic too (weight share +1): the merged line re-resolves its weight after the merge.
        return DimLineScore.MergeUpperBound(
            DimLineScore.GapShare(prepared.ScoreGapMm),
            RoomMergePair.FindFarthestOwnWallGap(prepared, Own),
            MeasureProportion(prepared.Span),
            DimLineScore.MassShareBound(UnitManager.FootToWholeMm(prepared.Length)));
    }

    internal DimLine RecalculateScore(DimLine line)
        => CompleteMeasuredScore(Measurer.MeasureAndScoreLine(line));

    /// <summary>Known-face score: measures <paramref name="faces"/> as given instead of collecting them. Stage 10 winners resolve boundary sources first; retained sources of stages 13-14 do not.</summary>
    internal DimLine ScoreWithKnownFaces(DimLine line, IReadOnlyList<DimLineMeasurement.Face> faces, bool resolveBoundarySources)
    {
        DimLine prepared = resolveBoundarySources ? ResolveBoundarySources(line) : line;
        return CompleteMeasuredScore(Measurer.MeasureAndScoreLine(WithWallAxisGap(prepared), faces));
    }

    /// <summary>Refreshes Crowding and LineCrossings of a set of lines against <see cref="GapObstacles"/>; the result keeps the input order.</summary>
    internal List<DimLine> RefreshCrowding(IReadOnlyList<DimLine> lines)
        => DimLineCrowding.RecalculateCrowdingAndCrossings(lines, GapObstacles);

    internal DimLine CompleteMeasuredScore(DimLine measured)
    {
        double? ownWall = RoomMergePair.FindFarthestOwnWallGap(measured, Own);
        DimLineScore score = measured.Score!.Value with { OwnWall = ownWall };
        return AddTextAndGapScores(measured with { OwnWall = ownWall, Score = score });
    }

    private DimLine AddTextAndGapScores(DimLine line)
    {
        DimLineScore baseScore = CalculatePositionScore(line.Score!.Value, line);
        PairTextPacking.Result text = Measurer.EvaluateTextPacking(line, _packing);

        DimLineScore score = baseScore with { DensityRows = text.DensityRows };
        return line with { Score = score };
    }

    private double MeasureProportion(RoomLineCornerJoin.AxisSpan span)
    {
        int forwardMm = MeasureGapMm(span);
        int backwardMm = MeasureGapMm(span.Reversed);
        return forwardMm == int.MaxValue || backwardMm == int.MaxValue ? 0 : DimLineScore.ProportionShare(forwardMm, backwardMm);
    }

    private DimLineScore CalculatePositionScore(DimLineScore score, DimLine line)
        => score with
        {
            Proportion = MeasureProportion(line.Span),
            Mass = DimLineScore.MassShare(UnitManager.FootToWholeMm(line.Length), line.Weight),
        };

    internal DimLine ResolveBoundarySources(DimLine line)
        => line.WithoutParallelWalls(Own).WithBoundaryWeight(View);

    internal DimLine EnsureScored(DimLine line)
        => line.Score is null ? RecalculateScore(WithWallAxisGap(line)) : line;
}
