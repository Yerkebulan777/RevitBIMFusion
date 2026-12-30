using Autodesk.Revit.DB;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Rooms;
using AutoDimensionModule.Settings;
using AutoDimensionModule.Walls;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Lines;

internal sealed class DimLineContext(
    View view,
    IDimLineMeasurer measurer,
    IReadOnlyList<PlanWallAxes.Axis> wallAxes,
    IReadOnlyList<PlanWallAxes.Axis> gapWalls,
    TraceIds traceIds)
{
    private readonly record struct SpanKey(double Dx, double Dy, double Nx, double Ny, double AlongMin, double AlongMax, double PerpOffset);

    private enum GapKind { WallAxis, FullDepth, Coefficient }

    private readonly Dictionary<(SpanKey Span, GapKind Kind), int> _axisGapCache = [];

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

    /// <summary>Gap obstacles: gap walls plus column edges; obstacles for the score Gap, Proportion and Crowding; a column constrains a merged axis through its centre and half-extents (<see cref="ColumnCenters"/>), never through these edges. Production carries the plan outlines in an <see cref="OutlineObstacleSet"/>.</summary>
    internal IGapObstacles GapObstacles { get; init; } = new AxisObstacleList(gapWalls);

    /// <summary>Column centres and half-extents in plan: a merged axis that runs past a column keeps <see cref="DimensionThresholds.RoomOffsetBaseRightOrBelowMm"/> ahead or on Revit's text side, and <see cref="DimensionThresholds.RoomOffsetBaseLeftOrAboveMm"/> behind on the non-text side from its face.</summary>
    internal IReadOnlyList<ColumnCenter> ColumnCenters { get; init; } = [];

    internal List<RoomOutline> RoomOutlines { get; } = [];

    private ILookup<long, PlanWallAxes.Axis>? _own;

    /// <summary>Own elements by host Id: wall axes, zero-width gap walls, column location points. Lazy: <see cref="ColumnCenters"/> is set after construction.</summary>
    internal ILookup<long, PlanWallAxes.Axis> Own => _own ??= WallAxes
        .Concat(GapWalls.Where(static wall => wall.HalfWidth == 0))
        .Concat(ColumnCenters.SelectMany(PlanWallAxes.ColumnPointAxes))
        .ToLookup(static wall => wall.HostId);

    internal int MeasureGapMm(RoomLineCornerJoin.AxisSpan span) => MeasureCachedGapMm(span, GapKind.FullDepth);

    // Score-only obstacles (cross walls, columns) never reach WallAxisGapMm: it orders creation and the front gap.
    private int MeasureCachedGapMm(RoomLineCornerJoin.AxisSpan span, GapKind kind)
    {
        var key = (new SpanKey(span.Direction.X, span.Direction.Y, span.ShiftNormal.X, span.ShiftNormal.Y, span.AlongMin, span.AlongMax, span.PerpOffset), kind);
        if (!_axisGapCache.TryGetValue(key, out int gapMm))
        {
            gapMm = kind switch
            {
                GapKind.WallAxis => PlanWallAxes.MeasureMeanAxisGapMm(span, GapWalls),
                GapKind.Coefficient => PlanWallAxes.MeasureScoreGapMm(span, GapObstacles, weightedGap: true),
                _ => PlanWallAxes.MeasureScoreGapMm(span, GapObstacles),
            };
            _axisGapCache.Add(key, gapMm);
        }

        return gapMm;
    }

    internal DimLine WithWallAxisGap(DimLine line)
    {
        return line with
        {
            WallAxisGapMm = MeasureCachedGapMm(line.Span, GapKind.WallAxis),
            ScoreGapMm = MeasureCachedGapMm(line.Span, GapKind.Coefficient),
        };
    }

    internal DimLine PrepareAndScoreLine(DimLine line)
        => PrepareAndScoreLine(line, includeTextRows: true);

    // DimStep.CrossMerge logs compact scores without rows. Rescore packs the surviving chains.
    internal DimLine PrepareAndScoreLine(DimLine line, bool includeTextRows)
        => CompleteMeasuredScore(Measurer.MeasureAndScoreLine(WithWallAxisGap(ResolveBoundarySources(line))), includeTextRows);

    internal DimLineScore CalculateMergeScoreUpperBound(DimLine line)
    {
        DimLine prepared = WithWallAxisGap(line.WithoutParallelWalls(Own).WithoutFarAuxiliaryWalls(Own));
        // The merge scores its lines in full (DimLineScore.Calculate), so every coefficient the bound does not measure stays optimistic (+1):
        // MeanDensity (no faces yet), Area, StepDensity, Crowding; Collision is +1 (perpendicular walls alone can reach it, so 0 would undercut a measured line); Mass is optimistic too (weight share +1): the merged line re-resolves its weight after the merge.
        return DimLineScore.MergeUpperBound(
            DimLineScore.GapShare(prepared.ScoreGapMm),
            RoomMergePair.FindFarthestOwnWallGap(prepared, Own),
            MeasureProportion(prepared.Span),
            DimLineScore.MassShareBound(UnitManager.FootToWholeMm(prepared.Length)));
    }

    private DimLine RecalculateScore(DimLine line)
        => CompleteMeasuredScore(Measurer.MeasureAndScoreLine(line));

    /// <summary>Known-face score: measures <paramref name="faces"/> as given instead of collecting them. DimStep.SmallRoom winners resolve boundary sources first. DimStep.Dimensions and later use the retained sources.</summary>
    internal DimLine ScoreWithKnownFaces(DimLine line, IReadOnlyList<DimLineMeasurement.Face> faces, bool resolveBoundarySources)
    {
        DimLine prepared = resolveBoundarySources ? ResolveBoundarySources(line) : line;
        return CompleteMeasuredScore(Measurer.MeasureAndScoreLine(WithWallAxisGap(prepared), faces));
    }

    /// <summary>Scores a fresh line set: <see cref="PrepareAndScoreLine"/> per line, then one crowding and crossing refresh of the whole set. Order is preserved.</summary>
    internal List<DimLine> Score(IReadOnlyList<DimLine> lines)
        => RefreshCrowding([.. lines.Select(PrepareAndScoreLine)]);

    /// <summary>
    /// The completion boundary after merges and trims: re-measures every scored line (the measurer once per line),
    /// gives unscored lines only wall-axis gaps, and refreshes the whole set against <see cref="GapObstacles"/>.
    /// </summary>
    internal List<DimLine> Rescore(IReadOnlyList<DimLine> lines)
        => RefreshCrowding([.. lines.Select(RescoredLine)]);

    private DimLine RescoredLine(DimLine line)
        => line.Score is null ? WithWallAxisGap(line) : RecalculateScore(line);

    /// <summary>
    /// Refreshes Gap, Crowding and LineCrossings of a set of lines against <see cref="GapObstacles"/>; the result keeps the input order.
    /// The completion boundary after a line set changed: <see cref="Score"/> and <see cref="Rescore"/> bundle it — call directly only right after a set mutation.
    /// Pass <paramref name="removed"/> and <paramref name="merged"/> when the mutation was one merge: the context then re-checks
    /// only the lines the merge can reach, and the result stays the full-refresh one.
    /// </summary>
    internal List<DimLine> RefreshCrowding(IReadOnlyList<DimLine> lines, List<DimLine>? removed = null, DimLine? merged = null)
        => removed is null || merged is null
            ? DimLineCrowding.RecalculateCrowdingAndCrossings(lines, GapObstacles)
            : DimLineCrowding.RefreshAfterMerge(lines, removed, merged, GapObstacles);

    internal DimLine CompleteMeasuredScore(DimLine measured, bool includeTextRows = true)
    {
        double? ownWall = RoomMergePair.FindFarthestOwnWallGap(measured, Own);
        DimLineScore baseScore = measured.Score!.Value with
        {
            OwnWall = ownWall,
            Proportion = MeasureProportion(measured.Span),
            Mass = DimLineScore.MassShare(UnitManager.FootToWholeMm(measured.Length), measured.Weight),
        };
        double rows = includeTextRows ? Measurer.EvaluateTextPacking(measured).DensityRows : 0;
        return measured with
        {
            OwnWall = ownWall,
            Score = baseScore with { DensityRows = rows },
            BuildingCenter = BuildingCenter ?? measured.BuildingCenter,
        };
    }

    private double MeasureProportion(RoomLineCornerJoin.AxisSpan span)
    {
        int forwardMm = MeasureGapMm(span);
        int backwardMm = MeasureGapMm(span.Reversed);
        return forwardMm == int.MaxValue || backwardMm == int.MaxValue ? 0 : DimLineScore.ProportionShare(forwardMm, backwardMm);
    }

    internal DimLine ResolveBoundarySources(DimLine line)
        => line.WithoutParallelWalls(Own).WithoutFarAuxiliaryWalls(Own).WithBoundaryWeight(View);

    internal DimLine EnsureScored(DimLine line)
        => line.Score is null ? RecalculateScore(WithWallAxisGap(line)) : line;
}
