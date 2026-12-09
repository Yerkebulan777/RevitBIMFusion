using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed class DimLineContext(
    View view,
    IDimLineMeasurer measurer,
    IReadOnlyList<PlanWallAxes.Axis> wallAxes,
    IReadOnlyList<PlanWallAxes.Axis> gapWalls,
    TraceIds traceIds)
{
    private readonly record struct SpanKey(double Dx, double Dy, double Nx, double Ny, double AlongMin, double AlongMax, double PerpOffset);

    private readonly PairTextPacking _packing = new();
    private readonly Dictionary<(SpanKey Span, bool Score), int> _axisGapCache = [];

    internal View View { get; } = view;

    internal XYZ? BuildingCenter { get; init; }

    private IDimLineMeasurer Measurer { get; } = measurer;

    internal TraceIds TraceIds { get; } = traceIds;

    /// <summary>Wall axes: non-thin, non-curtain walls at the room cut plane; reach targets for extended lines and, with zero-width gap walls, the <see cref="Own"/> lookup.</summary>
    internal IReadOnlyList<PlanWallAxes.Axis> WallAxes { get; } = wallAxes;

    /// <summary>Gap walls: visible thick walls (a curtain wall has half-width 0); they measure the wall-axis gap and the pair wall tests.</summary>
    internal IReadOnlyList<PlanWallAxes.Axis> GapWalls { get; } = gapWalls;

    /// <summary>Shift obstacles: gap walls plus the axes of existing dimensions; placement shifts stop at them.</summary>
    internal IReadOnlyList<PlanWallAxes.Axis> ShiftObstacles { get; init; } = gapWalls;

    /// <summary>Gap obstacles: gap walls plus column edges; obstacles for the score Gap, Proportion and Crowding; a column constrains a merged axis through its centre and half-extents (<see cref="ColumnCenters"/>), never through these edges.</summary>
    internal IReadOnlyList<PlanWallAxes.Axis> GapObstacles { get; init; } = gapWalls;

    /// <summary>Column centres and half-extents in plan: a merged axis that runs past a column keeps <see cref="DimensionThresholds.RoomOffsetBaseRightOrBelowMm"/> ahead or on Revit's text side, and <see cref="DimensionThresholds.RoomOffsetBaseLeftOrAboveMm"/> behind on the non-text side from its face.</summary>
    internal IReadOnlyList<ColumnCenter> ColumnCenters { get; init; } = [];

    internal List<RoomOutline> RoomOutlines { get; } = [];

    internal ILookup<long, PlanWallAxes.Axis> Own { get; } = wallAxes
        .Concat(gapWalls.Where(static wall => wall.HalfWidth == 0))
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

    /// <summary>Known-face score: measures <paramref name="faces"/> as given instead of collecting them. Stage 09 winners resolve boundary sources first. Stages 12-14 use the retained sources.</summary>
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
        return AddTextAndGapScores(measured with
        {
            OwnWall = ownWall,
            Score = score,
            BuildingCenter = BuildingCenter ?? measured.BuildingCenter,
        });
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
