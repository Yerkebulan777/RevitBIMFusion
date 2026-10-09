using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Services.TextLayout;
using CommonUtils.Logging;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// logLayoutDetail — галочка этапа 14: Information и debug-trace. Warning/Error всегда.
internal sealed class DimensionTextLayoutSession(
    int viewScale,
    PlanHostSnapshot hosts,
    List<TextOutline> placedTextOutlines,
    bool logLayoutDetail)
{
    private readonly List<CreatedChain> _created = [];
    private readonly List<PendingText> _pending = [];
    private readonly Dictionary<LabelPoint, IReadOnlyList<LabelQuad>> _obstacles = [];
    private readonly Dictionary<ElementId, LabelMetrics> _types = [];
    private readonly Dictionary<string, PendingText> _byKey = [];
    private readonly Dictionary<LabelPoint, ElementId?> _roomAtPoint = [];
    private bool? _hasRooms;
    private sealed record CreatedChain(Dimension Dimension, TextLayoutChainAxes Layout);
    private sealed record PendingText(Dimension Dimension, DimensionSegment? Segment, LayoutLabel Label, IReadOnlyList<LabelQuad> Obstacles, LabelCandidate Snapshot)
    {
        internal LabelQuad Contour { get; set; }
    }

    internal void Remember(Dimension dimension, TextLayoutChainAxes layout) => _created.Add(new CreatedChain(dimension, layout));

    internal void DrawTextContours(ViewPlan view, DebugLineHelper.PlanDebugLineAppearance appearance)
    {
        Document doc = view.Document;
        double cutZ = hosts.CutElevation;
        double minLength = doc.Application.ShortCurveTolerance;
        for (int i = 0; i < _pending.Count; i++)
        {
            DrawFrame(doc, view, _pending[i].Contour, cutZ, minLength, appearance);
        }
    }

    internal void Snapshot()
    {
        var layoutSegments = new List<TextLayoutSegment>();
        var handles = new List<DimensionSegment?>();
        int skippedLabels = 0;
        int skippedChains = 0;
        for (int i = 0; i < _created.Count; i++)
        {
            CreatedChain chain = _created[i];
            layoutSegments.Clear();
            handles.Clear();
            bool readable = DimensionTextPositions.TryReadLayoutSegments(chain.Dimension, layoutSegments, handles);
            int expected = Math.Max(1, chain.Dimension.NumberOfSegments);
            if (layoutSegments.Count < expected)
            {
                skippedLabels += expected - layoutSegments.Count;
                skippedChains++;
            }

            if (!readable)
            {
                continue;
            }

            Place(chain.Dimension, chain.Layout, layoutSegments, handles);
        }

        if (skippedLabels > 0)
        {
            LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Warning, nameof(DimensionTextLayoutSession), $"Раскладка: пропущено {skippedLabels} подписей в {skippedChains} размерах — недоступны TextPosition или Value.", null);
        }
    }

    internal LabelLayoutResult Solve()
    {
        if (_pending.Count == 0)
        {
            return new LabelLayoutResult([], 0, []);
        }

        IReadOnlyList<LayoutLabel> labels = _pending.ConvertAll(item => item.Label);
        IReadOnlyList<IReadOnlyList<LabelQuad>> obstacles = _pending.ConvertAll(item => item.Obstacles);
        return LabelBatchLayout.Run(labels, obstacles);
    }

    // Шаг 16 Анализ: подписи по размерам. Placements идут в порядке _pending.
    internal Dictionary<ElementId, List<LabelFact>> LabelFacts(LabelLayoutResult result)
    {
        var facts = new Dictionary<ElementId, List<LabelFact>>();
        for (int i = 0; i < _pending.Count; i++)
        {
            PendingText pending = _pending[i];
            LabelCandidate? chosen = i < result.Placements.Length ? result.Placements[i] : null;
            if (!facts.TryGetValue(pending.Dimension.Id, out List<LabelFact>? chain))
            {
                chain = [];
                facts.Add(pending.Dimension.Id, chain);
            }

            chain.Add(new LabelFact(
                UnitManager.FootToMm(pending.Label.Width),
                UnitManager.FootToMm(pending.Label.Height),
                chosen is null,
                result.Traces is { } traces && i < traces.Count ? traces[i].RejectedCount : 0));
        }

        return facts;
    }

    internal LabelViewApplyResult Apply(LabelLayoutResult result)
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
                componentResults.Add(new LabelApplyComponentResult(LabelApplyStatus.NotApplied, false, plan.TextKeys));
                continue;
            }

            LabelApplyComponentResult component = ApplyComponent(plan);
            componentResults.Add(component);
            abort = component.AbortGroup;
        }

        LabelViewApplyResult layout = LabelApply.Summarize(componentResults, abort);

        // Error — сбой записи TextPosition / ApplyFailure; Partial («места нет») — Warning, не HadError.
        LogLevel level = layout.Succeeded
            ? LogLevel.Information
            : layout.AbortTransaction
                || layout.Components.Any(static c => c.Status == LabelApplyStatus.ApplyFailure)
                ? LogLevel.Error
                : LogLevel.Warning;
        if (level == LogLevel.Information && !logLayoutDetail)
        {
            return layout;
        }

        string message = layout.Message.Length == 0
            ? "Раскладка: " + _pending.Count + " текстов."
            : "Раскладка: " + _pending.Count + "текст. " + layout.Message;
        message += DescribeStationary(result, layout);
        string body = "## Раскладка текста (" + _pending.Count + ")\n" + message;
        if (logLayoutDetail && LogManager.IsEnabled(LogLevel.Debug))
        {
            body += "\n" + string.Join("\n", TraceLines(result));
        }

        LogManager.ResolveLogger().Write(
            DateTime.Now,
            level,
            nameof(DimensionTextLayoutSession),
            body,
            null);
        return layout;
    }

    // По строке на текст: роль, выбранное место, чем отклонены первые места. Без места — первыми.
    private IEnumerable<string> TraceLines(LabelLayoutResult result)
    {
        if (result.Traces is not { } traces)
        {
            return [];
        }

        LabelCandidate?[] placements = result.Placements;
        return Enumerable.Range(0, Math.Min(_pending.Count, traces.Count))
            .OrderBy(i => placements[i] is null ? 0 : 1)
            .Select(i => DescribeTrace(i, placements[i], traces[i], placements));
    }

    private string DescribeTrace(int i, LabelCandidate? chosen, LabelTrace trace, LabelCandidate?[] placements)
    {
        LayoutLabel label = _pending[i].Label;
        double segMm = UnitManager.FootToMm(label.Length);
        double widthMm = UnitManager.FootToMm(label.Width);
        string role = $"{trace.Role.Kind} к={trace.Role.AlongPreference}" + (trace.Role.StackGroupId > 0 ? $" столбик={trace.Role.StackGroupId}" : string.Empty);
        // У коротких пометки «уехал вдоль» нет — только Fit.
        bool fitAlong = LabelClassifier.IsFit(label)
            && chosen is not null
            && Math.Abs(chosen.AlongShift) > LabelLayoutConfig.GeometryTolerance;
        string place = chosen is null
            ? "места нет, штатная позиция"
            : DescribeSlot(chosen) + (fitAlong ? " уехал вдоль" : string.Empty);
        string neighbors = fitAlong ? DescribeNeighbors(i, placements) : string.Empty;
        string swap = trace.SwappedWith < 0 ? string.Empty : $"; обмен с {Describe(trace.SwappedWith)}";
        string rejected = string.Empty;
        if (trace.Rejected.Count > 0)
        {
            string shown = trace.RejectedCount > trace.Rejected.Count
                ? $" ({trace.Rejected.Count}/{trace.RejectedCount})"
                : string.Empty;
            rejected = $"; отказы{shown}: " + string.Join(", ", trace.Rejected.ConvertAll(item => $"{DescribeSlot(item.Candidate)} {(item.Blocker < 0 ? "препятствие" : "текст " + Describe(item.Blocker))}"));
        }

        return $"Текст {Describe(i)} {segMm:0}мм шир{widthMm:0}мм {label.CharCount}зн {role}: {place}{neighbors}{swap}; отклонено: препятствие {trace.ByObstacle}, текст {trace.ByPlaced}{rejected}";
    }

    // «размер[номер в цепочке]».
    private string Describe(int pendingIndex) => $"{_pending[pendingIndex].Dimension.Id}[{_pending[pendingIndex].Label.Sequence}]";

    private static string DescribeAlongShift(LabelCandidate candidate) =>
        $"сдвиг {UnitManager.FootToMm(candidate.AlongShift):+0;-0;0}мм";

    private static string DescribeSlot(LabelCandidate candidate) =>
        $"ряд{candidate.Row} шаг{candidate.Step} {(candidate.Side > 0 ? "своя" : "обратная")} {DescribeAlongShift(candidate)}";

    private string DescribeNeighbors(int i, LabelCandidate?[] placements)
    {
        PendingText me = _pending[i];
        int seq = me.Label.Sequence;
        var parts = new List<string>(2);
        for (int j = 0; j < _pending.Count; j++)
        {
            if (j == i || _pending[j].Dimension.Id != me.Dimension.Id)
            {
                continue;
            }

            int neighbor = _pending[j].Label.Sequence;
            if (neighbor != seq - 1 && neighbor != seq + 1)
            {
                continue;
            }

            LabelCandidate? slot = j < placements.Length ? placements[j] : null;
            string shift = slot is null ? "нет места" : DescribeAlongShift(slot);
            parts.Add($"[{neighbor}] {UnitManager.FootToMm(_pending[j].Label.Length):0}мм {shift}");
        }

        return parts.Count == 0 ? string.Empty : "; соседи: " + string.Join(", ", parts);
    }

    private string DescribeStationary(LabelLayoutResult result, LabelViewApplyResult layout)
    {
        int fit = 0;
        int writes = 0;
        for (int p = 0; p < result.Plans.Count; p++)
        {
            LabelComponentPlan plan = result.Plans[p];
            LabelApplyComponentResult applied = layout.Components[p];
            for (int i = 0; i < plan.TextKeys.Count; i++)
            {
                if (!_byKey.TryGetValue(plan.TextKeys[i], out PendingText? pending))
                {
                    continue;
                }

                LabelCandidate? candidate = plan.Chosen[i];
                if (LabelClassifier.IsFit(pending.Label) && candidate is not null)
                {
                    fit++;
                }

                double shift = candidate is null ? 0 : (candidate.Position - pending.Snapshot.Position).Length;
                if (!layout.AbortTransaction && applied.Status == LabelApplyStatus.AppliedValidated
                    && candidate is { HasLeader: true } && shift > LabelLayoutConfig.ApplyTolerance)
                {
                    writes++;
                }
            }
        }

        return $" Помещаются={fit}; короткие={_pending.Count - fit}; записан сдвиг={writes}.";
    }

    private void Place(Dimension dimension, TextLayoutChainAxes context, List<TextLayoutSegment> layoutSegments, List<DimensionSegment?> handles)
    {
        if (layoutSegments.Count == 0)
        {
            return;
        }

        XYZ along = VectorHelper.CanonicalPlanAxis(context.Along);
        XYZ normal = context.ShiftNormal.IsZeroLength() ? XYZ.BasisZ.CrossProduct(along) : context.ShiftNormal.Normalize();
        IReadOnlyList<LabelQuad> obstacles = CollectObstacles(along);
        int chainId = _pending.Count == 0 ? 0 : _pending[^1].Label.ChainId + 1;
        var alongPoint = new LabelPoint(along.X, along.Y);
        List<LabelPoint> centers = layoutSegments.ConvertAll(segment => new LabelPoint(segment.Center.X, segment.Center.Y));

        int[] order = LabelChainKeys.OrderByAlong(centers, alongPoint);
        string chainKey = LabelChainKeys.FromSource(dimension.UniqueId, alongPoint, centers, order);
        Document document = dimension.Document;
        for (int sequence = 0; sequence < order.Length; sequence++)
        {
            int index = order[sequence];
            DimensionSegment? segment = handles[index];
            LabelMetrics metrics = Resolve(dimension).ForText(layoutSegments[index].Text);
            XYZ origin = segment is null ? dimension.Origin : segment.Origin;
            ElementId? home = RoomAt(document, centers[index]);
            AlongDirection roomAlong = AlongDirection.None;
            if (home is null && HasRooms(document))
            {
                (home, roomAlong) = LabelRoomAlongProbe.TryNearest(
                    centers[index],
                    alongPoint,
                    UnitManager.MmToFoot(DimensionThresholds.ElementSearchMm),
                    UnitManager.MmToFoot(DimensionThresholds.AlongProbeStepMm) * LabelRoomAlongProbe.MaxAlongProbeMultiples,
                    point => RoomAt(document, point));
            }

            var label = new LayoutLabel(
                _pending.Count,
                chainId,
                sequence,
                layoutSegments[index].Length,
                new LabelPoint(origin.X, origin.Y),
                centers[index],
                alongPoint,
                new LabelPoint(normal.X, normal.Y),
                metrics.Width,
                metrics.Height,
                metrics.BottomOffset,
                chainKey,
                layoutSegments[index].Text.CharCount)
            {
                TextOffset = metrics.TextOffset,
                RoomAlong = roomAlong,
                StaysInRoom = home is not null ? point => RoomAt(document, point) == home
                    : HasRooms(document) ? null
                    : LayoutLabel.AnyPoint,
            };
            LabelCandidate snapshot = LabelCandidates.Default(label);
            var pending = new PendingText(dimension, segment, label, obstacles, snapshot) { Contour = snapshot.Frame };
            _pending.Add(pending);
            _byKey[snapshot.TextKey] = pending;
        }
    }

    // В модели нет размещённых помещений — правила помещений не действуют.
    private bool HasRooms(Document document) =>
        _hasRooms ??= new FilteredElementCollector(document)
            .OfCategory(BuiltInCategory.OST_Rooms)
            .WhereElementIsNotElementType()
            .OfType<SpatialElement>()
            .Any(static room => room.Area > 0);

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

    private LabelMetrics Resolve(Dimension dimension) => Glyphs(dimension.DimensionType);

    // Тот же кэш читает ReferenceLedger до NewDimension.
    internal LabelMetrics Glyphs(DimensionType type)
    {
        if (_types.TryGetValue(type.Id, out LabelMetrics cached))
        {
            return cached;
        }

        LabelMetrics metrics = DimensionTextMetrics.FromDimensionType(type, viewScale);
        _types.Add(type.Id, metrics);
        return metrics;
    }

    private LabelApplyComponentResult ApplyComponent(LabelComponentPlan plan)
    {
        var pendingItems = new PendingText[plan.TextKeys.Count];
        for (int i = 0; i < plan.TextKeys.Count; i++)
        {
            if (!_byKey.TryGetValue(plan.TextKeys[i], out PendingText? pending))
            {
                return new LabelApplyComponentResult(LabelApplyStatus.ApplyFailure, false, plan.TextKeys, LabelRejectReason.ApplyMismatch);
            }

            pendingItems[i] = pending;
        }

        List<string> unresolved = [.. plan.TextKeys.Where((_, i) => plan.Chosen[i] is null)];

        if (unresolved.Count > 0)
        {
            return new LabelApplyComponentResult(
                LabelApplyStatus.NotApplied,
                false,
                unresolved,
                RejectReason: plan.RejectReason == LabelRejectReason.None ? LabelRejectReason.NoCandidate : plan.RejectReason);
        }

        for (int i = 0; i < plan.Chosen.Count; i++)
        {
            LabelCandidate candidate = plan.Chosen[i]!;
            if (candidate.HasLeader
                && (candidate.Position - pendingItems[i].Snapshot.Position).Length > LabelLayoutConfig.ApplyTolerance)
            {
                XYZ position = new(candidate.Position.X, candidate.Position.Y, hosts.CutElevation);
                if (!TextShiftHelper.TrySetTextPosition(pendingItems[i].Dimension, pendingItems[i].Segment, position, requiresLeader: true))
                {
                    return new LabelApplyComponentResult(LabelApplyStatus.ApplyFailure, true, plan.TextKeys, LabelRejectReason.RevitWriteFailure);
                }

                pendingItems[i].Contour = candidate.Frame;
            }
        }

        return new LabelApplyComponentResult(LabelApplyStatus.AppliedValidated, false, []);
    }

    private IReadOnlyList<LabelQuad> CollectObstacles(XYZ along)
    {
        var key = new LabelPoint(along.X, along.Y);
        if (_obstacles.TryGetValue(key, out IReadOnlyList<LabelQuad>? cached))
        {
            return cached;
        }

        List<LabelQuad> quads = hosts.CollectObstacles(along);
        quads.AddRange(placedTextOutlines.ConvertAll(outline => outline.ToQuad()));
        _obstacles.Add(key, quads);
        return quads;
    }

    // Рисует ту же повёрнутую рамку, по которой раскладка проверяет занятость.
    private static void DrawFrame(Document doc, ViewPlan view, LabelQuad frame, double cutZ, double minLength, DebugLineHelper.PlanDebugLineAppearance appearance)
    {
        LabelPoint width = frame.Axis * frame.HalfWidth;
        LabelPoint height = frame.Up * frame.HalfHeight;
        XYZ left = Corner(frame.Center - width - height);
        XYZ right = Corner(frame.Center + width - height);
        XYZ topRight = Corner(frame.Center + width + height);
        XYZ topLeft = Corner(frame.Center - width + height);
        DrawSegment(doc, view, left, right, minLength, appearance);
        DrawSegment(doc, view, right, topRight, minLength, appearance);
        DrawSegment(doc, view, topRight, topLeft, minLength, appearance);
        DrawSegment(doc, view, topLeft, left, minLength, appearance);

        XYZ Corner(LabelPoint point) => new(point.X, point.Y, cutZ);
    }

    private static void DrawSegment(Document doc, ViewPlan view, XYZ start, XYZ end, double minLength, DebugLineHelper.PlanDebugLineAppearance appearance)
    {
        if (start.DistanceTo(end) < minLength)
        {
            return;
        }

        DebugLineHelper.TryDraw(doc, view, Line.CreateBound(start, end), appearance);
    }
}
