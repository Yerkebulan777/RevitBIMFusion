using Autodesk.Revit.DB;
using System.Text;
using AutoDimensionModule.Services.TextLayout;
using CommonUtils.Logging;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed class DimensionTextLayoutSession(int viewScale, PlanHostSnapshot hosts, List<TextOutline> placedTextOutlines)
{
    internal const string ProxyOutlineName = "11 DIM Proxy";
    // Place/Reject/Obstacle/Leader больше не рисуются; имена нужны, чтобы снять линии прошлых прогонов.
    internal static readonly string[] DebugStyleNames =
        ["11 DIM Place", ProxyOutlineName, "11 DIM Reject", "11 DIM Obstacle", "11 DIM Leader"];
#if DEBUG
    private static readonly Color _proxyOutlineColor = new(0, 255, 0);
#endif
    private readonly List<CreatedChain> _created = [];
    private readonly List<PendingText> _pending = [];
    private readonly Dictionary<LabelPoint, IReadOnlyList<LabelBox>> _obstacles = [];
    private readonly Dictionary<ElementId, TextGlyphMetrics> _types = [];
    private readonly Dictionary<string, PendingText> _byKey = [];
    private readonly Dictionary<LabelPoint, ElementId?> _roomAtPoint = [];
    private sealed record CreatedChain(Dimension Dimension, TextLayoutChainAxes Layout);
    private sealed record PendingText(Dimension Dimension, DimensionSegment? Segment, LayoutLabel Label, IReadOnlyList<LabelBox> Obstacles, LabelCandidate Snapshot);

    internal void Remember(Dimension dimension, TextLayoutChainAxes layout) => _created.Add(new CreatedChain(dimension, layout));

    internal void Snapshot()
    {
        var layoutSegments = new List<TextLayoutSegment>();
        var handles = new List<DimensionSegment?>();
        var skipped = new StringBuilder();
        for (int i = 0; i < _created.Count; i++)
        {
            CreatedChain chain = _created[i];
            layoutSegments.Clear();
            handles.Clear();
            bool readable = DimensionTextPositions.TryReadLayoutSegments(chain.Dimension, layoutSegments, handles);
            int expected = Math.Max(1, chain.Dimension.NumberOfSegments);
            if (layoutSegments.Count < expected)
            {
                skipped.AppendLine($"  id={chain.Dimension.Id}: пропущено {expected - layoutSegments.Count}/{expected} подписей — недоступны TextPosition или Value.");
            }

            if (!readable)
            {
                continue;
            }

            Place(chain.Dimension, chain.Layout, layoutSegments, handles);
        }

        if (skipped.Length > 0)
        {
            LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Warning, nameof(DimensionTextLayoutSession), "Раскладка: пропуски чтения.\n" + skipped, null);
        }
    }

    internal LabelLayoutResult Solve()
    {
        if (_pending.Count == 0)
        {
            return new LabelLayoutResult([], 0, []);
        }

        IReadOnlyList<LayoutLabel> labels = _pending.ConvertAll(item => item.Label);
        IReadOnlyList<IReadOnlyList<LabelBox>> obstacles = _pending.ConvertAll(item => item.Obstacles);
        return LabelBatchLayout.Run(labels, obstacles, TimeSpan.FromMilliseconds(LabelLayoutConfig.ViewBudgetMs));
    }

    internal LabelViewApplyResult Apply(ViewPlan view, LabelLayoutResult result)
    {
        if (_pending.Count == 0)
        {
            return LabelApply.Summarize([], abortTransaction: false);
        }

        var componentResults = new List<LabelApplyComponentResult>(result.Plans.Count);
        bool abort = false;
        foreach (LabelComponentPlan plan in result.Plans)
        {
            if (abort)
            {
                componentResults.Add(new LabelApplyComponentResult(plan.ComponentKey, LabelApplyStatus.NotApplied, false, plan.TextKeys, SearchStatus: plan.SearchStatus));
                continue;
            }

            LabelApplyComponentResult component = ApplyComponent(plan);
            componentResults.Add(component);
            abort = component.AbortGroup;
        }

        LabelViewApplyResult layout = LabelApply.Summarize(componentResults, abort);
#if DEBUG
        if (!layout.AbortTransaction)
        {
            DrawProxyBoxes(view);
        }
#else
        _ = view;
#endif

        string message = layout.Message.Length == 0
            ? "Раскладка: " + _pending.Count + " текстов."
            : "Раскладка: " + _pending.Count + " текстов. " + layout.Message;
        message += DescribeStationary(result, layout);
        LogManager.ResolveLogger().Write(DateTime.Now, layout.Succeeded ? LogLevel.Information : LogLevel.Warning, nameof(DimensionTextLayoutSession), message, null);
        return layout;
    }

    private string DescribeStationary(LabelLayoutResult result, LabelViewApplyResult layout)
    {
        var details = new StringBuilder();
        int fit = 0;
        int shortCount = 0;
        int writes = 0;
        for (int p = 0; p < result.Plans.Count; p++)
        {
            LabelComponentPlan plan = result.Plans[p];
            LabelApplyComponentResult applied = layout.Components[p];
            for (int i = 0; i < plan.TextKeys.Count; i++)
            {
                if (!_byKey.TryGetValue(plan.TextKeys[i], out PendingText? pending))
                {
                    details.AppendLine("  Не найден текст по ключу: " + plan.TextKeys[i]);
                    continue;
                }

                LayoutLabel label = pending.Label;
                if (LabelClassifier.IsFit(label))
                {
                    fit++;
                    continue;
                }

                shortCount++;
                LabelCandidate? candidate = plan.Chosen[i];
                double shift = candidate is null ? 0 : (candidate.Position - pending.Snapshot.Position).Length;
                if (!layout.AbortTransaction && applied.Status == LabelApplyStatus.AppliedValidated
                    && candidate is { HasLeader: true } && shift > LabelLayoutConfig.ApplyToleranceFt)
                {
                    writes++;
                    continue;
                }

                string reason = StationaryReason(applied, layout.AbortTransaction);
                double lengthMm = label.Length * 304.8;
                double fitMm = label.Width * 304.8;
                double shiftMm = shift * 304.8;
                int number = label.Sequence + 1;
                details.AppendLine($"  id={pending.Dimension.Id}, текст={number} по оси: L={lengthMm:F1} мм < порог={fitMm:F1} мм; сдвиг плана={shiftMm:F2} мм; {reason}.");
            }
        }

        return $" Помещаются={fit}; короткие={shortCount}; записан сдвиг={writes} (до Commit).\n" + details;
    }

    private static string StationaryReason(LabelApplyComponentResult applied, bool abort)
    {
        if (abort)
        {
            return "отмена всей TX Apply из-за ошибки записи TextPosition";
        }

        if (applied.Status != LabelApplyStatus.AppliedValidated)
        {
            return applied.SearchStatus == LabelSolveStatus.TimeLimit
                ? "лимит поиска; отсутствие места не доказано"
                : $"не применён; статус={applied.Status}, причина группы={applied.RejectReason}";
        }

        return "сдвиг не превышает допуск записи TextPosition";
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
        Document document = dimension.Document;
        for (int sequence = 0; sequence < order.Length; sequence++)
        {
            int index = order[sequence];
            DimensionSegment? segment = handles[index];
            TextGlyphMetrics metrics = Resolve(dimension);
            XYZ origin = segment is null ? dimension.Origin : segment.Origin;
            LabelShiftSteps shifts = metrics.ShiftSteps;
            ElementId? home = RoomAt(document, centers[index]);
            var label = new LayoutLabel(_pending.Count, chainId, sequence, layoutSegments[index].Length, new LabelPoint(origin.X, origin.Y), centers[index], alongPoint, new LabelPoint(normal.X, normal.Y), metrics.Width, metrics.Height, metrics.BottomOffset, chainKey, shifts.RowPitch, shifts.Along)
            {
                TextOffset = metrics.TextOffset,
                StaysInRoom = home is null ? null : point => RoomAt(document, point) == home,
            };
            LabelCandidate snapshot = LabelCandidates.Default(label);
            var pending = new PendingText(dimension, segment, label, obstacles, snapshot);
            _pending.Add(pending);
            _byKey[snapshot.TextKey] = pending;
        }
    }

    private ElementId? RoomAt(Document document, LabelPoint point)
    {
        if (_roomAtPoint.TryGetValue(point, out ElementId? cached))
        {
            return cached;
        }

        ElementId? id = null;
        try
        {
            id = document.GetRoomAtPoint(new XYZ(point.X, point.Y, hosts.CutElevation))?.Id;
        }
        catch (Autodesk.Revit.Exceptions.ArgumentException)
        {
            // GetRoomAtPoint бросает ArgumentException на NaN/Inf.
        }

        _roomAtPoint.Add(point, id);
        return id;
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
        Parameter offsetParameter = dimensionType.get_Parameter(BuiltInParameter.TEXT_DIST_TO_LINE)
            ?? throw new InvalidOperationException($"Не читается TEXT_DIST_TO_LINE у типа размера «{dimensionType.Name}».");
        double textOffset = offsetParameter.AsDouble() * viewScale;
        try
        {
            LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight, viewScale);
            return new TextGlyphMetrics(metrics.ProxyWidth, metrics.ProxyHeight, metrics.BottomOffset) { TextOffset = textOffset };
        }
        catch (InvalidOperationException)
        {
            throw new InvalidOperationException($"Не читается TEXT_SIZE (или ≤ 0) у типа размера «{dimensionType.Name}».");
        }
    }

    private LabelApplyComponentResult ApplyComponent(LabelComponentPlan plan)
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
            }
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
    private void DrawProxyBoxes(ViewPlan view)
    {
        Document doc = view.Document;
        double cutZ = hosts.CutElevation;
        double minLength = doc.Application.ShortCurveTolerance;
        DebugLineHelper.PlanDebugLineAppearance proxy = DebugLineHelper.CreateAppearance(doc, ProxyOutlineName, _proxyOutlineColor, lineWeight: 5);
        for (int i = 0; i < _pending.Count; i++)
        {
            PendingText pending = _pending[i];
            if (!DimensionTextPositions.TryRead(pending.Dimension, pending.Segment, out XYZ position))
            {
                continue;
            }

            LayoutLabel label = pending.Label with { DefaultPosition = new LabelPoint(position.X, position.Y) };
            LabelCandidate actual = LabelCandidates.Default(label);
            DrawBox(doc, view, actual.Box, cutZ, minLength, proxy);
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
