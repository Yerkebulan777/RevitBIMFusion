using Autodesk.Revit.DB;
using AutoDimensionModule.Services.TextLayout;
using CommonUtils.Logging;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.Diagnostics;

namespace AutoDimensionModule.Services;

internal sealed class DimensionTextLayoutSession(int viewScale, PlanHostSnapshot hosts, List<TextOutline> placedTextOutlines)
{
    internal const string PlacedOutlineName = "11 DIM Place";
    internal const string RejectedOutlineName = "11 DIM Reject";
    internal const string ObstacleOutlineName = "11 DIM Obstacle";
    internal const string LeaderOutlineName = "11 DIM Leader";
    internal static readonly string[] DebugStyleNames = [PlacedOutlineName, RejectedOutlineName, ObstacleOutlineName, LeaderOutlineName];
    private static readonly Color _placedOutlineColor = new(0, 200, 0);
    private static readonly Color _rejectedOutlineColor = new(220, 80, 0);
    private static readonly Color _obstacleOutlineColor = new(40, 80, 200);
    private static readonly Color _leaderOutlineColor = new(180, 0, 180);
    private readonly List<Outline> _placedOutlines = [];
    private readonly List<PendingText> _pending = [];
    private readonly Dictionary<LabelPoint, IReadOnlyList<LabelBox>> _obstacles = [];
    private readonly Dictionary<ElementId, TextGlyphMetrics> _types = [];
    private readonly Dictionary<string, PendingText> _byKey = [];
    private readonly List<LabelCandidate> _debugLeaders = [];
    private readonly List<TextLayoutSegment> _layoutSegments = [];
    private readonly List<DimensionSegment?> _handles = [];
    private IReadOnlyList<LabelBox> _rejectedBoxes = [];
    private TimeSpan _snapshotTime;
    private TimeSpan _solveTime;
    private int _textPositionReads;
    private int _textPositionWrites;
    private int _resetWrites;
    private int _subTransactions;

    private sealed record PendingText(Dimension Dimension, DimensionSegment? Segment, LayoutLabel Label, TextGlyphMetrics Metrics, IReadOnlyList<LabelBox> Obstacles, LabelCandidate Snapshot);

    internal void Snapshot(Dimension dimension, TextLayoutChainAxes context)
    {
        var snapshotTime = Stopwatch.StartNew();
        _layoutSegments.Clear();
        _handles.Clear();
        bool readable = DimensionTextPositions.TryReadLayoutSegments(dimension, _layoutSegments, _handles, out int textPositionReads);
        _textPositionReads += textPositionReads;
        if (readable)
        {
            AddSnapshot(dimension, context, _layoutSegments, _handles);
        }

        snapshotTime.Stop();
        _snapshotTime += snapshotTime.Elapsed;
    }

    internal LabelLayoutResult Solve()
    {
        if (_pending.Count == 0)
        {
            return new LabelLayoutResult([], 0, []);
        }

        var labels = new LayoutLabel[_pending.Count];
        var obstacles = new IReadOnlyList<LabelBox>[_pending.Count];
        for (int i = 0; i < _pending.Count; i++)
        {
            labels[i] = _pending[i].Label;
            obstacles[i] = _pending[i].Obstacles;
        }

        var solveTime = Stopwatch.StartNew();
        LabelLayoutResult result = LabelBatchLayout.Run(labels, obstacles, TimeSpan.FromMilliseconds(LabelLayoutConfig.ViewBudgetMs));
        solveTime.Stop();
        _solveTime = solveTime.Elapsed;

        var rejected = new List<LabelBox>();
        foreach (LabelComponentPlan plan in result.Plans)
        {
            if (plan.RejectedBoxes is { } boxes)
            {
                rejected.AddRange(boxes);
            }
        }

        _rejectedBoxes = rejected;
        return result;
    }

    internal LabelViewApplyResult Apply(LabelLayoutResult result)
    {
        if (_pending.Count == 0)
        {
            return LabelApply.Summarize([], abortTransaction: false);
        }

        var componentResults = new List<LabelApplyComponentResult>(result.Plans.Count);
        var applied = new List<LabelCandidate>();
        var environment = new List<LabelCandidate>();
        var environmentBoxes = new List<LabelBox>();
        foreach (PendingText pending in _pending)
        {
            environmentBoxes.AddRange(pending.Obstacles);
        }

        var applyTime = Stopwatch.StartNew();
        bool abort = false;
        foreach (LabelComponentPlan plan in result.Plans)
        {
            if (abort)
            {
                componentResults.Add(new LabelApplyComponentResult(plan.ComponentKey, LabelApplyStatus.NotApplied, false, plan.TextKeys, SearchStatus: plan.SearchStatus));
                continue;
            }

            LabelApplyComponentResult component = ApplyComponent(plan, environment, applied);
            componentResults.Add(component);
            if (component.RestoreFailed)
            {
                abort = true;
            }
        }

        if (!abort && !LabelApply.ValidateTogether(applied, environmentBoxes))
        {
            abort = true;
        }

        applyTime.Stop();
        LabelViewApplyResult view = LabelApply.Summarize(componentResults, abort);
        if (!view.AbortTransaction)
        {
            foreach (LabelCandidate candidate in applied)
            {
                if (!_byKey.TryGetValue(candidate.TextKey, out PendingText? pending))
                {
                    continue;
                }

                XYZ point = new(candidate.Position.X, candidate.Position.Y, hosts.CutElevation);
                XYZ along = new(pending.Label.Along.X, pending.Label.Along.Y, 0);
                RegisterPlacedOutline(pending.Metrics.CreateProxyOutline(point, along));
            }
        }

        LabelLayoutDiagnostics diagnostics = result.Diagnostics;
        string message = $"Раскладка: {_pending.Count} текстов; Snapshot {_snapshotTime.TotalMilliseconds:F1} мс; Solve {_solveTime.TotalMilliseconds:F1} мс (classify {diagnostics.ClassificationTime.TotalMilliseconds:F1}, candidates {diagnostics.CandidateTime.TotalMilliseconds:F1}, place {diagnostics.PlacementTime.TotalMilliseconds:F1}); Apply {applyTime.Elapsed.TotalMilliseconds:F1} мс / {result.Plans.Count} комп.; TextPosition reads {_textPositionReads}, writes {_textPositionWrites}, resets {_resetWrites}; SubTX {_subTransactions}; explicit Regenerate 0; candidates {diagnostics.CandidateCount}, obstacle checks {diagnostics.ObstacleChecks}, collision checks {diagnostics.CollisionChecks}; unresolved {view.UnresolvedCount}; Apply {(view.Succeeded ? "AppliedValidated" : view.Partial ? "частичный" : "отказ")}.";
        foreach (LabelComponentPlan plan in result.Plans)
        {
            if (plan.RejectReason != LabelRejectReason.None)
            {
                message += $" {plan.ComponentKey}:{plan.RejectReason}";
            }
        }

        LogManager.ResolveLogger().Write(DateTime.Now, view.Succeeded ? LogLevel.Information : LogLevel.Warning, nameof(DimensionTextLayoutSession), message, null);
        return view;
    }

    private void AddSnapshot(Dimension dimension, TextLayoutChainAxes context, List<TextLayoutSegment> layoutSegments, List<DimensionSegment?> handles)
    {
        if (layoutSegments.Count == 0)
        {
            return;
        }

        XYZ along = VectorHelper.CanonicalPlanAxis(context.Along);
        XYZ normal = context.Perpendicular.IsZeroLength() ? XYZ.BasisZ.CrossProduct(along) : context.Perpendicular.Normalize();
        IReadOnlyList<LabelBox> obstacles = CollectObstacles(along);
        int chainId = _pending.Count == 0 ? 0 : _pending[^1].Label.ChainId + 1;
        var alongPoint = new LabelPoint(along.X, along.Y);
        var centers = new List<LabelPoint>(layoutSegments.Count);
        for (int i = 0; i < layoutSegments.Count; i++)
        {
            centers.Add(new LabelPoint(layoutSegments[i].Center.X, layoutSegments[i].Center.Y));
        }

        int[] order = LabelChainKeys.OrderByAlong(centers, alongPoint);
        string chainKey = LabelChainKeys.FromSource(dimension.UniqueId, alongPoint, centers);
        TextGlyphMetrics metrics = Resolve(dimension);
        double fitClearance = LabelLayoutConfig.SheetMmToModelFt(LabelLayoutConfig.FitClearanceSheetMm, viewScale);
        LabelShiftSteps shifts = metrics.ShiftSteps;
        double orderTolerance = LabelLayoutConfig.SheetMmToModelFt(LabelLayoutConfig.OrderToleranceSheetMm, viewScale);
        for (int sequence = 0; sequence < order.Length; sequence++)
        {
            int index = order[sequence];
            DimensionSegment? segment = handles[index];
            XYZ origin = segment is null ? dimension.Origin : segment.Origin;
            var label = new LayoutLabel(_pending.Count, chainId, sequence, layoutSegments[index].Length, new LabelPoint(origin.X, origin.Y), centers[index], alongPoint, new LabelPoint(normal.X, normal.Y), metrics.Width, metrics.Height, metrics.BottomOffset, fitClearance, orderTolerance, chainKey, shifts.RowPitch, shifts.Along);
            LabelCandidate snapshot = LabelCandidates.Default(label);
            var pending = new PendingText(dimension, segment, label, metrics, obstacles, snapshot);
            _pending.Add(pending);
            _byKey[snapshot.TextKey] = pending;
        }
    }

    private TextGlyphMetrics Resolve(Dimension dimension)
    {
        DimensionType type = dimension.DimensionType;
        if (_types.TryGetValue(type.Id, out TextGlyphMetrics cached))
        {
            return cached;
        }

        TextGlyphMetrics metrics = FromType(type, viewScale);
        _types.Add(type.Id, metrics);
        return metrics;
    }

    private static TextGlyphMetrics FromType(DimensionType dimensionType, int viewScale)
    {
        double glyphHeight = (dimensionType.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? 0) * viewScale;
        try
        {
            LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight, viewScale);
            return new TextGlyphMetrics(metrics.ProxyWidth, metrics.ProxyHeight, metrics.BottomOffset);
        }
        catch (InvalidOperationException)
        {
            throw new InvalidOperationException($"Не читается TEXT_SIZE (или ≤ 0) у типа размера «{dimensionType.Name}».");
        }
    }

    private LabelApplyComponentResult ApplyComponent(LabelComponentPlan plan, List<LabelCandidate> environment, List<LabelCandidate> validated)
    {
        var snapshots = new LabelCandidate[plan.TextKeys.Count];
        var pendingItems = new PendingText[plan.TextKeys.Count];
        var chosenObstacles = new List<IReadOnlyList<LabelBox>>(plan.TextKeys.Count);
        for (int i = 0; i < plan.TextKeys.Count; i++)
        {
            if (!_byKey.TryGetValue(plan.TextKeys[i], out PendingText? pending))
            {
                return new LabelApplyComponentResult(plan.ComponentKey, LabelApplyStatus.ApplyFailure, false, plan.TextKeys, SearchStatus: plan.SearchStatus, RejectReason: LabelRejectReason.ApplyMismatch);
            }

            pendingItems[i] = pending;
            snapshots[i] = pending.Snapshot;
            chosenObstacles.Add(pending.Obstacles);
        }

        var written = new bool[plan.TextKeys.Count];
        var actuals = new LabelCandidate?[plan.TextKeys.Count];
        bool complete = true;
        var chosen = new List<LabelCandidate>(plan.Chosen.Count);
        for (int i = 0; i < plan.Chosen.Count; i++)
        {
            if (plan.Chosen[i] is not { } candidate)
            {
                complete = false;
                actuals[i] = snapshots[i];
                continue;
            }

            chosen.Add(candidate);
        }

        if (!complete)
        {
            return ResetComponent(plan, pendingItems, snapshots, environment);
        }

        if (chosen.Count > 0 && !LabelApply.Preview(chosen, chosenObstacles))
        {
            for (int i = 0; i < snapshots.Length; i++)
            {
                actuals[i] = snapshots[i];
            }

            return LabelApply.Decide(plan, snapshots, actuals, written, chosenObstacles, environment);
        }

        Document doc = pendingItems[0].Dimension.Document;
        _subTransactions++;
        bool committed = TransactionHelper.TrySubTransaction(doc, () =>
        {
            for (int i = 0; i < plan.Chosen.Count; i++)
            {
                LabelCandidate candidate = plan.Chosen[i]!;
                if (!candidate.HasLeader)
                {
                    continue;
                }

                if (!Write(pendingItems[i], candidate))
                {
                    return false;
                }

                written[i] = true;
            }

            for (int i = 0; i < plan.Chosen.Count; i++)
            {
                LabelCandidate intended = plan.Chosen[i]!;
                if (!TryReadActual(pendingItems[i], intended, out LabelCandidate actual) || !LabelApply.MatchesForecast(intended, actual))
                {
                    return false;
                }

                actuals[i] = actual;
            }

            var applied = new LabelCandidate[plan.Chosen.Count];
            for (int i = 0; i < plan.Chosen.Count; i++)
            {
                applied[i] = actuals[i]!;
            }

            return LabelApply.Preview(applied, chosenObstacles) && EnvironmentClear(applied, environment);
        });

        if (!committed)
        {
            for (int i = 0; i < pendingItems.Length; i++)
            {
                written[i] = false;
                actuals[i] = ReadOrSnapshot(pendingItems[i], snapshots[i]);
            }
        }

        LabelApplyComponentResult result = LabelApply.Decide(plan, snapshots, actuals, written, chosenObstacles, environment);
        if (result.Status == LabelApplyStatus.AppliedValidated)
        {
            for (int i = 0; i < actuals.Length; i++)
            {
                if (actuals[i] is { } actual)
                {
                    environment.Add(actual);
                    validated.Add(actual);
                    if (actual.HasLeader)
                    {
                        _debugLeaders.Add(actual);
                    }
                }
            }
        }

        return result;
    }

    private LabelApplyComponentResult ResetComponent(LabelComponentPlan plan, PendingText[] pendingItems, LabelCandidate[] snapshots, List<LabelCandidate> environment)
    {
        var actuals = new LabelCandidate?[pendingItems.Length];
        Document doc = pendingItems[0].Dimension.Document;
        _subTransactions++;
        bool committed = TransactionHelper.TrySubTransaction(doc, () =>
        {
            for (int i = 0; i < pendingItems.Length; i++)
            {
                _resetWrites++;
                if (!TextShiftHelper.TryResetTextPosition(pendingItems[i].Dimension, pendingItems[i].Segment))
                {
                    return false;
                }
            }

            for (int i = 0; i < pendingItems.Length; i++)
            {
                if (!TryReadActual(pendingItems[i], snapshots[i], out LabelCandidate actual))
                {
                    return false;
                }

                actuals[i] = actual;
            }

            return true;
        });

        if (!committed)
        {
            for (int i = 0; i < pendingItems.Length; i++)
            {
                actuals[i] = ReadOrSnapshot(pendingItems[i], snapshots[i]);
            }
        }

        LabelApplyComponentResult result = LabelApply.ConfirmReset(plan, snapshots, actuals, committed);
        if (result.Status == LabelApplyStatus.ResetToStaff)
        {
            for (int i = 0; i < actuals.Length; i++)
            {
                if (actuals[i] is { } actual)
                {
                    environment.Add(actual);
                }
            }
        }

        return result;
    }

    private static bool EnvironmentClear(IReadOnlyList<LabelCandidate> applied, IReadOnlyList<LabelCandidate> environment)
    {
        for (int i = 0; i < applied.Count; i++)
        {
            for (int other = 0; other < environment.Count; other++)
            {
                if (LabelGeometry.Conflicts(applied[i], environment[other]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private bool TryReadActual(PendingText pending, LabelCandidate intended, out LabelCandidate actual)
    {
        _textPositionReads++;
        if (!DimensionTextPositions.TryRead(pending.Dimension, pending.Segment, out XYZ point))
        {
            actual = intended;
            return false;
        }

        actual = LabelApply.ObserveActual(intended, new LabelPoint(point.X, point.Y));
        return true;
    }

    private LabelCandidate ReadOrSnapshot(PendingText pending, LabelCandidate snapshot)
    {
        return TryReadActual(pending, snapshot, out LabelCandidate actual) ? actual : snapshot;
    }

    private IReadOnlyList<LabelBox> CollectObstacles(XYZ along)
    {
        var key = new LabelPoint(along.X, along.Y);
        if (_obstacles.TryGetValue(key, out IReadOnlyList<LabelBox>? cached))
        {
            return cached;
        }

        List<Outline> outlines = hosts.CollectObstacles(along);
        outlines.AddRange(placedTextOutlines.ConvertAll(outline => outline.ToOutline(hosts.CutElevation)));
        List<LabelBox> boxes = outlines.ConvertAll(outline => new LabelBox(outline.MinimumPoint.X, outline.MinimumPoint.Y, outline.MaximumPoint.X, outline.MaximumPoint.Y));
        _obstacles.Add(key, boxes);
        return boxes;
    }

    private bool Write(PendingText pending, LabelCandidate candidate)
    {
        XYZ position = new(candidate.Position.X, candidate.Position.Y, hosts.CutElevation);
        _textPositionWrites++;
        return TextShiftHelper.TrySetTextPosition(pending.Dimension, pending.Segment, position, requiresLeader: true);
    }

    private void RegisterPlacedOutline(TextOutline outline)
    {
        placedTextOutlines.Add(outline);
        _placedOutlines.Add(outline.ToOutline(hosts.CutElevation));
    }

    internal void DrawPlacedOutlines(ViewPlan view)
    {
        Document doc = view.Document;
        double cutZ = hosts.CutElevation;
        double minLength = doc.Application.ShortCurveTolerance;
        DebugLineHelper.PlanDebugLineAppearance placed = DebugLineHelper.CreateAppearance(doc, PlacedOutlineName, _placedOutlineColor);
        DebugLineHelper.PlanDebugLineAppearance rejected = DebugLineHelper.CreateAppearance(doc, RejectedOutlineName, _rejectedOutlineColor);
        DebugLineHelper.PlanDebugLineAppearance obstacle = DebugLineHelper.CreateAppearance(doc, ObstacleOutlineName, _obstacleOutlineColor);
        DebugLineHelper.PlanDebugLineAppearance leader = DebugLineHelper.CreateAppearance(doc, LeaderOutlineName, _leaderOutlineColor);
        foreach (Outline outline in _placedOutlines)
        {
            DrawOutline(doc, view, outline, cutZ, minLength, placed);
        }

        for (int i = 0; i < _rejectedBoxes.Count; i++)
        {
            DrawBox(doc, view, _rejectedBoxes[i], cutZ, minLength, rejected);
        }

        foreach (IReadOnlyList<LabelBox> boxes in _obstacles.Values)
        {
            for (int i = 0; i < boxes.Count; i++)
            {
                DrawBox(doc, view, boxes[i], cutZ, minLength, obstacle);
            }
        }

        foreach (LabelCandidate candidate in _debugLeaders)
        {
            DrawSegment(doc, view, candidate.Origin, candidate.Elbow, cutZ, minLength, leader);
            DrawSegment(doc, view, candidate.Elbow, candidate.End, cutZ, minLength, leader);
        }
    }

    private static void DrawOutline(Document doc, ViewPlan view, Outline outline, double cutZ, double minLength, DebugLineHelper.PlanDebugLineAppearance appearance)
    {
        XYZ[] corners = PlanOutline.Corners(outline, cutZ);
        for (int idx = 0; idx < corners.Length; idx++)
        {
            DrawSegment(doc, view, new LabelPoint(corners[idx].X, corners[idx].Y), new LabelPoint(corners[(idx + 1) % corners.Length].X, corners[(idx + 1) % corners.Length].Y), cutZ, minLength, appearance);
        }
    }

    private static void DrawBox(Document doc, ViewPlan view, LabelBox box, double cutZ, double minLength, DebugLineHelper.PlanDebugLineAppearance appearance)
    {
        DrawSegment(doc, view, new LabelPoint(box.MinX, box.MinY), new LabelPoint(box.MaxX, box.MinY), cutZ, minLength, appearance);
        DrawSegment(doc, view, new LabelPoint(box.MaxX, box.MinY), new LabelPoint(box.MaxX, box.MaxY), cutZ, minLength, appearance);
        DrawSegment(doc, view, new LabelPoint(box.MaxX, box.MaxY), new LabelPoint(box.MinX, box.MaxY), cutZ, minLength, appearance);
        DrawSegment(doc, view, new LabelPoint(box.MinX, box.MaxY), new LabelPoint(box.MinX, box.MinY), cutZ, minLength, appearance);
    }

    private static void DrawSegment(Document doc, ViewPlan view, LabelPoint start, LabelPoint end, double cutZ, double minLength, DebugLineHelper.PlanDebugLineAppearance appearance)
    {
        var a = new XYZ(start.X, start.Y, cutZ);
        var b = new XYZ(end.X, end.Y, cutZ);
        if (a.DistanceTo(b) < minLength)
        {
            return;
        }

        DebugLineHelper.TryDraw(doc, view, Line.CreateBound(a, b), appearance);
    }
}
