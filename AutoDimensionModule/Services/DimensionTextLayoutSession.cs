using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Services.TextLayout;
using CommonUtils.Logging;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// logLayoutDetail — галочка этапа 13 (Общие грани и размеры): Information и debug-trace. Warning/Error всегда.
internal sealed class DimensionTextLayoutSession(
    int viewScale,
    PlanHostSnapshot hosts,
    List<TextOutline> placedTextOutlines,
    bool logLayoutDetail)
{
    private readonly List<CreatedChain> _created = [];
    private readonly List<PendingText> _pending = [];
    private readonly Dictionary<LabelPoint, LabelObstacles> _obstacles = [];
    private readonly Dictionary<string, PendingText> _byKey = [];
    private readonly Dictionary<LabelPoint, ElementId?> _roomAtPoint = [];
    private bool? _hasRooms;

    // Тот же кэш читает ReferenceLedger до NewDimension.
    internal DimensionTextMetrics Metrics { get; } = new(viewScale);

    // 8 направлений пробы на RoomProbeMm.
    private static readonly (double X, double Y)[] RoomProbes = [.. Enumerable.Range(0, 8).Select(static i =>
        (Math.Cos(Math.PI / 4 * i), Math.Sin(Math.PI / 4 * i)))];

    // Landed — цепочка с гранями, принятыми NewDimension: по ней Snapshot сверяет прогноз подписей.
    private sealed record CreatedChain(Dimension Dimension, TextLayoutChainAxes TextAxes, ChainFact? Landed);
    private sealed record PendingText(Dimension Dimension, DimensionSegment? Segment, LayoutLabel Label, LabelObstacles Obstacles, LabelCandidate Snapshot)
    {
        internal LabelQuad Contour { get; set; }
    }

    internal void Remember(Dimension dimension, TextLayoutChainAxes textAxes, ChainFact? landed = null) => _created.Add(new CreatedChain(dimension, textAxes, landed));

    internal int DrawTextContours(ViewPlan view, DebugLineHelper.PlanDebugLineAppearance appearance)
    {
        Document doc = view.Document;
        double cutZ = hosts.CutElevation;
        double minLength = doc.Application.ShortCurveTolerance;
        int createdLines = 0;
        foreach (PendingText pending in _pending)
        {
            createdLines += DrawFrame(doc, view, pending.Contour, cutZ, minLength, appearance);
        }

        return createdLines;
    }

    internal void Snapshot()
    {
        var layoutSegments = new List<TextLayoutSegment>();
        var handles = new List<DimensionSegment?>();
        int skippedLabels = 0;
        int skippedChains = 0;
        var calibration = new PlanTextForecast.Calibration();
        for (int i = 0; i < _created.Count; i++)
        {
            CreatedChain chain = _created[i];
            layoutSegments.Clear();
            handles.Clear();
            bool readable = DimensionTextPositions.TryReadLayoutSegments(chain.Dimension, layoutSegments, handles, hosts.CutElevation);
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

            int placed = _pending.Count;
            Place(chain.Dimension, chain.TextAxes, layoutSegments, handles);
            if (chain.Landed is ChainFact landed)
            {
                calibration.Add(
                    landed.TraceId,
                    PlanTextForecast.Labels(landed, Metrics.Get(chain.Dimension.DimensionType)),
                    [.. _pending.Skip(placed).Select(static pending => pending.Label)]);
            }
        }

        if (skippedLabels > 0)
        {
            LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Warning, nameof(DimensionTextLayoutSession), $"Раскладка: пропущено {skippedLabels} подписей в {skippedChains} размерах — недоступны TextPosition или Value.", null);
        }

        if (calibration.Chains > 0)
        {
            LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Information, nameof(DimensionTextLayoutSession), calibration.Summary(), null);
        }
    }

    internal LabelLayoutResult Solve()
    {
        if (_pending.Count == 0)
        {
            return new LabelLayoutResult([], 0, []);
        }

        IReadOnlyList<LayoutLabel> labels = _pending.ConvertAll(item => item.Label);
        IReadOnlyList<IReadOnlyList<LabelQuad>> obstacles = _pending.ConvertAll(item => item.Obstacles.Frames);
        return LabelBatchLayout.Run(labels, obstacles);
    }

    internal LabelQuad[] Forecast(LabelLayoutResult result) =>
        LabelForecast.Frames(result.Plans, _pending.ConvertAll(static pending => pending.Snapshot));

    // Шаг 15 Анализ: подписи по размерам. Placements идут в порядке _pending.
    internal Dictionary<ElementId, List<LabelFact>> LabelFacts(LabelLayoutResult result, LabelViewApplyResult applied)
    {
        var facts = new Dictionary<ElementId, List<LabelFact>>();
        var appliedKeys = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < result.Plans.Count && i < applied.Components.Count; i++)
        {
            if (!applied.AbortTransaction && applied.Components[i].Status == LabelApplyStatus.AppliedValidated)
            {
                appliedKeys.UnionWith(result.Plans[i].TextKeys);
            }
        }

        for (int i = 0; i < _pending.Count; i++)
        {
            PendingText pending = _pending[i];
            LabelCandidate? chosen = i < result.Placements.Length ? result.Placements[i] : null;
            if (!facts.TryGetValue(pending.Dimension.Id, out List<LabelFact>? chain))
            {
                chain = [];
                facts.Add(pending.Dimension.Id, chain);
            }

            LabelTrace? trace = result.Traces is { } traces && i < traces.Count ? traces[i] : null;
            bool isApplied = appliedKeys.Contains(pending.Snapshot.TextKey);
            (double mismatchMm, bool unread) = PositionCheck(pending, chosen, isApplied);
            LabelFact fact = LabelFact.FromLayout(
                pending.Snapshot,
                chosen,
                isApplied,
                trace?.RejectedCount ?? 0,
                trace?.ByObstacle ?? 0,
                trace?.ByPlaced ?? 0,
                mismatchMm,
                unread);
            LabelQuad frame = fact.Placement!.Frame;
            chain.Add(fact with { ObstacleConflicts = pending.Obstacles.Frames.Count(obstacle => frame.Intersects(obstacle)) });
        }

        return facts;
    }

    internal LabelViewApplyResult Apply(LabelLayoutResult result)
    {
        if (_pending.Count == 0)
        {
            return LabelApply.Summarize([], abortTransaction: false);
        }

        LabelViewApplyResult applied = LabelApply.Run(result.Plans, GetSnapshot, TryWriteTextPosition);

        // Error — сбой записи TextPosition / ApplyFailure; Partial («места нет») — Warning, не HadError.
        LogLevel level = applied.Succeeded
            ? LogLevel.Information
            : applied.AbortTransaction
                || applied.Components.Any(static c => c.Status == LabelApplyStatus.ApplyFailure)
                ? LogLevel.Error
                : LogLevel.Warning;
        if (level == LogLevel.Information && !logLayoutDetail)
        {
            return applied;
        }

        string message = DescribeStationary(result, applied);
        if (applied.Message.Length > 0)
        {
            message += " " + applied.Message;
        }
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
        return applied;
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
        // У коротких пометки «уехал вдоль» нет — только Fit, сдвинутый на линии.
        bool fitAlong = LabelClassifier.IsFit(label)
            && chosen is not null
            && chosen.Row == 0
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
            PendingText pending = _pending[i];
            rejected = $"; отказы{shown}: " + string.Join(", ", trace.Rejected.ConvertAll(item =>
            {
                string blocker = item.Blocker < 0
                    ? "препятствие " + LabelTrace.DescribeObstacles(item.Candidate.Frame, pending.Obstacles.Entries)
                    : "текст " + Describe(item.Blocker);
                return $"{DescribeSlot(item.Candidate)} {blocker}";
            }));
        }

        return $"Текст {Describe(i)} {segMm:0}мм шир{widthMm:0}мм {label.CharCount}зн {role}: {place}{neighbors}{swap}; отклонено: препятствие {trace.ByObstacle}, текст {trace.ByPlaced}{rejected}";
    }

    // «размер[номер в цепочке]».
    private string Describe(int pendingIndex) => $"{_pending[pendingIndex].Dimension.Id}[{_pending[pendingIndex].Label.Sequence}]";

    private static string DescribeAlongShift(LabelCandidate candidate) =>
        $"сдвиг {UnitManager.FootToMm(candidate.AlongShift):+0;-0;0}мм";

    private static string DescribeSlot(LabelCandidate candidate) =>
        $"ряд{candidate.Row} шаг{candidate.Step} {(candidate.Side > 0 ? "своя" : "обратная")} {DescribeAlongShift(candidate)}{(candidate.OutOfRoom != 0 ? " вне помещения" : string.Empty)}";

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

    private string DescribeStationary(LabelLayoutResult result, LabelViewApplyResult applied)
    {
        int writes = 0;
        for (int p = 0; p < result.Plans.Count; p++)
        {
            LabelComponentPlan plan = result.Plans[p];
            LabelApplyComponentResult component = applied.Components[p];
            for (int i = 0; i < plan.TextKeys.Count; i++)
            {
                if (!_byKey.TryGetValue(plan.TextKeys[i], out PendingText? pending))
                {
                    continue;
                }

                LabelCandidate? candidate = plan.Chosen[i];
                double shift = candidate is null ? 0 : (candidate.Position - pending.Snapshot.Position).Length;
                if (!applied.AbortTransaction && component.Status == LabelApplyStatus.AppliedValidated
                    && candidate is { HasLeader: true } && shift > LabelLayoutConfig.ApplyTolerance)
                {
                    writes++;
                }
            }
        }

        return $"Перемещено: {writes}; не размещено: {applied.UnresolvedCount}.";
    }

    private void Place(Dimension dimension, TextLayoutChainAxes context, List<TextLayoutSegment> layoutSegments, List<DimensionSegment?> handles)
    {
        if (layoutSegments.Count == 0)
        {
            return;
        }

        XYZ along = VectorHelper.CanonicalPlanAxis(context.Along);
        XYZ normal = context.ShiftNormal.IsZeroLength() ? XYZ.BasisZ.CrossProduct(along) : context.ShiftNormal.Normalize();
        LabelObstacles obstacles = CollectObstacles(along);
        int chainId = _pending.Count == 0 ? 0 : _pending[^1].Label.ChainId + 1;
        var alongPoint = new LabelPoint(along.X, along.Y);
        List<LabelPoint> textPositions = layoutSegments.ConvertAll(segment => new LabelPoint(segment.TextPosition.X, segment.TextPosition.Y));

        int[] order = LabelChainKeys.OrderByAlong(textPositions, alongPoint);
        string chainKey = LabelChainKeys.FromSource(dimension.UniqueId, alongPoint, textPositions, order);
        Document document = dimension.Document;
        // Помещение центра каждого сегмента — один запрос на сегмент.
        ElementId?[] homes = [.. handles.ConvertAll(handle =>
        {
            XYZ at = handle is null ? dimension.Origin : handle.Origin;
            return RoomAt(document, new LabelPoint(at.X, at.Y));
        })];
        bool[] inRoom = [.. homes.Select(static home => home is not null)];

        for (int sequence = 0; sequence < order.Length; sequence++)
        {
            int index = order[sequence];
            DimensionSegment? segment = handles[index];
            LabelMetrics typeMetrics = Metrics.Get(dimension.DimensionType);
            LabelMetrics metrics = typeMetrics.ForText(layoutSegments[index].Text);
            XYZ origin = segment is null ? dimension.Origin : segment.Origin;
            var segmentOrigin = new LabelPoint(origin.X, origin.Y);
            ElementId? home = homes[index];
            AlongDirection roomAlong = AlongDirection.None;
            // Центр сегмента и центры двух его соседей по цепочке вне помещений: подпись «без помещения» (StaysInRoom = null) — пробы вдоль нет.
            if (home is null && HasRooms(document) && LabelRoomAlongProbe.RoomNearby(inRoom, order, sequence))
            {
                (home, roomAlong) = LabelRoomAlongProbe.TryNearest(
                    segmentOrigin,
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
                textPositions[index],
                alongPoint,
                new LabelPoint(normal.X, normal.Y),
                metrics.Width,
                metrics.Height,
                metrics.BottomPad,
                chainKey,
                layoutSegments[index].Text.CharCount)
            {
                GlyphLift = metrics.GlyphLift,
                RoomAlong = roomAlong,
                StaysInRoom = home is not null ? point => NearRoom(document, point, home)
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

    // В помещении: центр рамки в нём или помещение ближе RoomProbeMm (проба по кругу).
    private bool NearRoom(Document document, LabelPoint point, ElementId home)
    {
        if (RoomAt(document, point) == home)
        {
            return true;
        }

        double reach = UnitManager.MmToFoot(LabelLayoutConfig.RoomProbeMm);
        foreach ((double x, double y) in RoomProbes)
        {
            if (RoomAt(document, new LabelPoint(point.X + (reach * x), point.Y + (reach * y))) == home)
            {
                return true;
            }
        }

        return false;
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

    // Проверка правильности Apply: записанная позиция должна совпасть с планом. Нечитаемая позиция — отдельный факт.
    private static (double MismatchMm, bool Unread) PositionCheck(PendingText pending, LabelCandidate? chosen, bool applied)
    {
        if (!applied
            || chosen is not { HasLeader: true }
            || (chosen.Position - pending.Snapshot.Position).Length <= LabelLayoutConfig.ApplyTolerance)
        {
            return (0, false);
        }

        if (!DimensionTextPositions.TryRead(pending.Dimension, pending.Segment, out XYZ actual))
        {
            return (0, true);
        }

        double dx = actual.X - chosen.Position.X;
        double dy = actual.Y - chosen.Position.Y;
        double distance = Math.Sqrt((dx * dx) + (dy * dy));
        return distance <= LabelLayoutConfig.ApplyTolerance ? (0, false) : (UnitManager.FootToMm(distance), false);
    }

    private LabelCandidate? GetSnapshot(string key) => _byKey.TryGetValue(key, out PendingText? pending) ? pending.Snapshot : null;

    private bool TryWriteTextPosition(string key, LabelCandidate candidate)
    {
        PendingText pending = _byKey[key];
        XYZ position = new(candidate.Position.X, candidate.Position.Y, hosts.CutElevation);
        if (!TextShiftHelper.TrySetTextPosition(pending.Dimension, pending.Segment, position, requiresLeader: true))
        {
            return false;
        }

        pending.Contour = candidate.Frame;
        return true;
    }

    private LabelObstacles CollectObstacles(XYZ along)
    {
        var key = new LabelPoint(along.X, along.Y);
        if (_obstacles.TryGetValue(key, out LabelObstacles? cached))
        {
            return cached;
        }

        List<LabelObstacle> entries = hosts.CollectObstacles(along);
        foreach (TextOutline outline in placedTextOutlines)
        {
            entries.Add(new LabelObstacle(outline.ToQuad(), $"сохранённый текст размера ElementId={outline.DimensionId}"));
        }
        var obstacles = new LabelObstacles(entries);
        _obstacles.Add(key, obstacles);
        return obstacles;
    }

    // Рисует ту же повёрнутую рамку, по которой раскладка проверяет занятость.
    internal static int DrawFrame(Document doc, ViewPlan view, LabelQuad frame, double cutZ, double minLength, DebugLineHelper.PlanDebugLineAppearance appearance)
    {
        LabelPoint width = frame.Axis * frame.HalfWidth;
        LabelPoint height = frame.Up * frame.HalfHeight;
        XYZ left = Corner(frame.Center - width - height);
        XYZ right = Corner(frame.Center + width - height);
        XYZ topRight = Corner(frame.Center + width + height);
        XYZ topLeft = Corner(frame.Center - width + height);
        int createdLines = DrawSegment(doc, view, left, right, minLength, appearance);
        createdLines += DrawSegment(doc, view, right, topRight, minLength, appearance);
        createdLines += DrawSegment(doc, view, topRight, topLeft, minLength, appearance);
        createdLines += DrawSegment(doc, view, topLeft, left, minLength, appearance);
        return createdLines;

        XYZ Corner(LabelPoint point) => new(point.X, point.Y, cutZ);
    }

    private static int DrawSegment(Document doc, ViewPlan view, XYZ start, XYZ end, double minLength, DebugLineHelper.PlanDebugLineAppearance appearance)
    {
        if (start.DistanceTo(end) < minLength)
        {
            return 0;
        }

        Line geometry = Line.CreateBound(start, end);
        ElementId? id = DebugLineHelper.TryDraw(doc, view, geometry, appearance);
        int createdLines = id is null ? 0 : 1;
        return createdLines;
    }
}
