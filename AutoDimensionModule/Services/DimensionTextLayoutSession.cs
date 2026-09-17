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
    internal const string ProxyOutlineName = "11 DIM Proxy";
    internal const string RejectedOutlineName = "11 DIM Reject";
    internal const string ObstacleOutlineName = "11 DIM Obstacle";
    internal const string LeaderOutlineName = "11 DIM Leader";
    internal static readonly string[] DebugStyleNames =
        [PlacedOutlineName, ProxyOutlineName, RejectedOutlineName, ObstacleOutlineName, LeaderOutlineName];
#if DEBUG
    private static readonly Color _placedOutlineColor = new(0, 200, 0);
    private static readonly Color _proxyOutlineColor = new(230, 190, 0);
    private static readonly Color _rejectedOutlineColor = new(220, 80, 0);
    private static readonly Color _obstacleOutlineColor = new(40, 80, 200);
    private static readonly Color _leaderOutlineColor = new(180, 0, 180);
    private readonly List<Outline> _placedOutlines = [];
    private readonly List<LabelCandidate> _debugLeaders = [];
#endif
    private readonly List<CreatedChain> _created = [];
    private readonly List<PendingText> _pending = [];
    private readonly Dictionary<LabelPoint, IReadOnlyList<LabelBox>> _obstacles = [];
    private readonly Dictionary<ElementId, TextGlyphMetrics> _types = [];
    private readonly Dictionary<string, PendingText> _byKey = [];
    private double _snapshotMs;
    private int _textReads;
    private double _solveMs;
    private sealed record CreatedChain(Dimension Dimension, TextLayoutChainAxes Layout);
    private sealed record PendingText(Dimension Dimension, DimensionSegment? Segment, LayoutLabel Label, TextGlyphMetrics Metrics, IReadOnlyList<LabelBox> Obstacles, LabelCandidate Snapshot);

    internal void Remember(Dimension dimension, TextLayoutChainAxes layout) => _created.Add(new CreatedChain(dimension, layout));

    internal void Snapshot()
    {
        var snapshotTime = Stopwatch.StartNew();
        var layoutSegments = new List<TextLayoutSegment>();
        var handles = new List<DimensionSegment?>();
        for (int i = 0; i < _created.Count; i++)
        {
            CreatedChain chain = _created[i];
            layoutSegments.Clear();
            handles.Clear();
            if (!DimensionTextPositions.TryReadLayoutSegments(chain.Dimension, layoutSegments, handles))
            {
                continue;
            }

            _textReads += handles.Count;
            Place(chain.Dimension, chain.Layout, layoutSegments, handles);
        }

        snapshotTime.Stop();
        _snapshotMs = snapshotTime.Elapsed.TotalMilliseconds;
    }

    internal LabelLayoutResult Solve()
    {
        var solveTime = Stopwatch.StartNew();
        if (_pending.Count == 0)
        {
            solveTime.Stop();
            _solveMs = solveTime.Elapsed.TotalMilliseconds;
            return new LabelLayoutResult([], 0, []);
        }

        IReadOnlyList<LayoutLabel> labels = _pending.ConvertAll(item => item.Label);
        IReadOnlyList<IReadOnlyList<LabelBox>> obstacles = _pending.ConvertAll(item => item.Obstacles);
        LabelLayoutResult result = LabelBatchLayout.Run(labels, obstacles, TimeSpan.FromMilliseconds(LabelLayoutConfig.ViewBudgetMs));
        solveTime.Stop();
        _solveMs = solveTime.Elapsed.TotalMilliseconds;
        return result;
    }

    internal LabelViewApplyResult Apply(ViewPlan view, LabelLayoutResult result, double createMs)
    {
        if (_pending.Count == 0)
        {
            return LabelApply.Summarize([], abortTransaction: false);
        }

        var componentResults = new List<LabelApplyComponentResult>(result.Plans.Count);
        var applied = new List<LabelCandidate>();
        var applyTime = Stopwatch.StartNew();
        int writes = 0;
        bool abort = false;
        foreach (LabelComponentPlan plan in result.Plans)
        {
            if (abort)
            {
                componentResults.Add(new LabelApplyComponentResult(plan.ComponentKey, LabelApplyStatus.NotApplied, false, plan.TextKeys, SearchStatus: plan.SearchStatus));
                continue;
            }

            LabelApplyComponentResult component = ApplyComponent(plan, applied, ref writes);
            componentResults.Add(component);
            abort = component.AbortGroup;
        }

        applyTime.Stop();
        LabelViewApplyResult layout = LabelApply.Summarize(componentResults, abort);
#if DEBUG
        if (!layout.AbortTransaction)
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

            DrawPlacedOutlines(view, result.DebugRejectedBoxes);
        }
#else
        _ = view;
#endif

        string message =
            $"Раскладка: {_pending.Count} текстов, create {createMs:F1} мс, snapshot {_snapshotMs:F1} мс / {_textReads} чтений, " +
            $"{_solveMs:F1} мс расчёта / {result.CandidateCount} созданных канд. / {result.ObstacleChecks} проверок статики / " +
            $"{result.PlacedConflictChecks} проверок размещённых / {result.OversizedObstacleCount} крупных препятствий, " +
            $"Apply {applyTime.Elapsed.TotalMilliseconds:F1} мс / {writes} записей / {result.Plans.Count} комп., TX 2, " +
            $"{layout.UnresolvedCount} текстов требуют проверки, Apply {(layout.Succeeded ? "AppliedValidated" : layout.Partial ? "частичный" : "отказ")}.";
        foreach (LabelComponentPlan plan in result.Plans)
        {
            if (plan.RejectReason != LabelRejectReason.None)
            {
                message += $" {plan.ComponentKey}:{plan.RejectReason}";
            }
        }

        LogManager.ResolveLogger().Write(DateTime.Now, layout.Succeeded ? LogLevel.Information : LogLevel.Warning, nameof(DimensionTextLayoutSession), message, null);
        return layout;
    }

    private void Place(Dimension dimension, TextLayoutChainAxes context, List<TextLayoutSegment> layoutSegments, List<DimensionSegment?> handles)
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
        List<LabelPoint> centers = layoutSegments.ConvertAll(segment => new LabelPoint(segment.Center.X, segment.Center.Y));

        int[] order = LabelChainKeys.OrderByAlong(centers, alongPoint);
        string chainKey = LabelChainKeys.FromSource(dimension.UniqueId, alongPoint, centers);
        for (int sequence = 0; sequence < order.Length; sequence++)
        {
            int index = order[sequence];
            DimensionSegment? segment = handles[index];
            TextGlyphMetrics metrics = Resolve(dimension);
            XYZ origin = segment is null ? dimension.Origin : segment.Origin;
            double fitClearance = LabelLayoutConfig.SheetMmToModelFt(LabelLayoutConfig.FitClearanceSheetMm, viewScale);
            LabelShiftSteps shifts = metrics.ShiftSteps;
            double orderTolerance = LabelLayoutConfig.SheetMmToModelFt(LabelLayoutConfig.OrderToleranceSheetMm, viewScale);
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

    private LabelApplyComponentResult ApplyComponent(LabelComponentPlan plan, List<LabelCandidate> validated, ref int writes)
    {
        var pendingItems = new PendingText[plan.TextKeys.Count];
        for (int i = 0; i < plan.TextKeys.Count; i++)
        {
            if (!_byKey.TryGetValue(plan.TextKeys[i], out PendingText? pending))
            {
                return new LabelApplyComponentResult(plan.ComponentKey, LabelApplyStatus.ApplyFailure, false, plan.TextKeys, SearchStatus: plan.SearchStatus, RejectReason: LabelRejectReason.ApplyMismatch);
            }

            pendingItems[i] = pending;
        }

        var unresolved = new List<string>();
        for (int i = 0; i < plan.Chosen.Count; i++)
        {
            if (plan.Chosen[i] is null)
            {
                unresolved.Add(plan.TextKeys[i]);
            }
        }

        if (unresolved.Count > 0)
        {
            return new LabelApplyComponentResult(
                plan.ComponentKey,
                LabelApplyStatus.NotApplied,
                false,
                unresolved,
                SearchStatus: plan.SearchStatus,
                RejectReason: plan.RejectReason == LabelRejectReason.None ? LabelRejectReason.NoCandidate : plan.RejectReason);
        }

        for (int i = 0; i < plan.Chosen.Count; i++)
        {
            LabelCandidate candidate = plan.Chosen[i]!;
            if (candidate.HasLeader
                && (candidate.Position - pendingItems[i].Snapshot.Position).Length > LabelLayoutConfig.ApplyToleranceFt)
            {
                XYZ position = new(candidate.Position.X, candidate.Position.Y, hosts.CutElevation);
                if (!TextShiftHelper.TrySetTextPosition(pendingItems[i].Dimension, pendingItems[i].Segment, position, requiresLeader: true))
                {
                    return new LabelApplyComponentResult(plan.ComponentKey, LabelApplyStatus.ApplyFailure, true, plan.TextKeys, SearchStatus: plan.SearchStatus, RejectReason: LabelRejectReason.RevitWriteFailure);
                }

                writes++;
            }

            validated.Add(candidate);
#if DEBUG
            if (candidate.HasLeader)
            {
                _debugLeaders.Add(candidate);
            }
#endif
        }

        return new LabelApplyComponentResult(plan.ComponentKey, LabelApplyStatus.AppliedValidated, false, []);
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

#if DEBUG
    private void RegisterPlacedOutline(TextOutline outline)
    {
        placedTextOutlines.Add(outline);
        _placedOutlines.Add(outline.ToOutline(hosts.CutElevation));
    }

    private void DrawPlacedOutlines(ViewPlan view, IReadOnlyList<LabelBox> rejectedBoxes)
    {
        Document doc = view.Document;
        double cutZ = hosts.CutElevation;
        double minLength = doc.Application.ShortCurveTolerance;
        DebugLineHelper.PlanDebugLineAppearance placed = DebugLineHelper.CreateAppearance(doc, PlacedOutlineName, _placedOutlineColor);
        DebugLineHelper.PlanDebugLineAppearance proxy = DebugLineHelper.CreateAppearance(doc, ProxyOutlineName, _proxyOutlineColor);
        DebugLineHelper.PlanDebugLineAppearance rejected = DebugLineHelper.CreateAppearance(doc, RejectedOutlineName, _rejectedOutlineColor);
        DebugLineHelper.PlanDebugLineAppearance obstacle = DebugLineHelper.CreateAppearance(doc, ObstacleOutlineName, _obstacleOutlineColor);
        DebugLineHelper.PlanDebugLineAppearance leader = DebugLineHelper.CreateAppearance(doc, LeaderOutlineName, _leaderOutlineColor);
        // Штатный AABB эталона — тот же LabelBox, по которому solver проверяет коллизии.
        for (int i = 0; i < _pending.Count; i++)
        {
            DrawBox(doc, view, _pending[i].Snapshot.Box, cutZ, minLength, proxy);
        }

        foreach (Outline outline in _placedOutlines)
        {
            DrawOutline(doc, view, outline, cutZ, minLength, placed);
        }

        for (int i = 0; i < rejectedBoxes.Count; i++)
        {
            DrawBox(doc, view, rejectedBoxes[i], cutZ, minLength, rejected);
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
#endif
}
