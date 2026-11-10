using System.Globalization;
using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Services.TextLayout;
using CommonUtils.Logging;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed class DimensionTextLayoutSession(
    int viewScale,
    PlanHostSnapshot hosts,
    List<TextOutline> placedTextOutlines,
    bool logLayoutDetail,
    IReadOnlyList<LabelQuad>? existingDimensionLines = null)
{
    private Document? _document;

    private readonly List<CreatedChain> _created = [];
    private readonly List<PendingText> _pending = [];
    private readonly List<ChainDimensionLine> _chainLines = [];
    private readonly Dictionary<LabelPoint, LabelObstacles> _obstacles = [];
    private readonly Dictionary<string, PendingText> _byKey = [];
    private TextLayoutPreparation<ElementId>? _preparation;
    private string _solveCost = string.Empty;
    private (PlanVerification.Forecast Plan, LabelLayoutReuse.Forecast? Layout)? _forecast;

    internal PlanVerification.Forecast? PlanForecast => _forecast?.Plan;

    internal void SetForecast(PlanVerification.Forecast plan, (LayoutLabel[] Labels, IReadOnlyList<LabelQuad>[] Obstacles, int[] TraceIds, LabelLayoutResult Result)? layout, ChainFact[] chains)
    {
        _forecast = (plan, layout is { } forecast
            ? new LabelLayoutReuse.Forecast(forecast.Labels, forecast.Obstacles, forecast.TraceIds, forecast.Result, chains)
            : null);
    }

    internal void ClearForecast() => _forecast = null;

    internal DimensionTextMetrics Metrics { get; } = new(viewScale);

    private sealed record CreatedChain(Dimension Dimension, TextLayoutChainAxes TextAxes, ChainFact? Landed);
    private sealed record PendingText(Dimension Dimension, DimensionSegment? Segment, LayoutLabel Label, LabelObstacles Obstacles, LabelCandidate Snapshot, ElementId? Home)
    {
        internal LabelQuad Contour { get; set; }
    }

    internal void RegisterCreatedDimension(Dimension dimension, TextLayoutChainAxes textAxes, ChainFact? landed = null) => _created.Add(new CreatedChain(dimension, textAxes, landed));

    internal IEnumerable<ChainFact> Landed => _created.Select(static chain => chain.Landed).OfType<ChainFact>();

    internal (ChainFact[] Chains, int Unread) ReadAcceptedMeasurements()
    {
        var chains = new List<ChainFact>();
        var unreadDetails = new List<string>();
        int unread = 0;
        foreach (CreatedChain created in _created)
        {
            if (created.Landed is not ChainFact planned)
            {
                unread++;
                unreadDetails.Add("Created dimension has no recorded supports.");
                continue;
            }

            try
            {
                Reference[] references = [.. created.Dimension.References.Cast<Reference>()];
                var witnesses = new List<WitnessFact>();
                foreach (Reference reference in references)
                {
                    string key = reference.ConvertToStableRepresentation(created.Dimension.Document);
                    long host = ElementIdHelper.GetRaw(reference.ElementId);
                    WitnessFact[] matches = [.. planned.Witnesses.Where(witness => witness.ReferenceKey == key || (witness.Host == WitnessHost.Grid && witness.HostId == host))];
                    if (matches.Length != 1)
                    {
                        unread++;
                        unreadDetails.Add($"#{planned.TraceId} dimension {planned.DimensionId}: reference {key}, host {host}, matches {matches.Length}.");
                        continue;
                    }

                    witnesses.Add(matches[0]);
                }

                int segments = created.Dimension.NumberOfSegments;
                bool valuesKnown = segments == 0 ? created.Dimension.Value.HasValue
                    : created.Dimension.Segments.Cast<DimensionSegment>().All(static segment => segment.Value.HasValue);
                if (!valuesKnown || witnesses.Count < 2 || Math.Max(1, segments) != witnesses.Count - 1)
                {
                    unread++;
                    unreadDetails.Add($"#{planned.TraceId} dimension {planned.DimensionId}: values {(valuesKnown ? "read" : "unread")}, segments {segments}, matched references {witnesses.Count}/{references.Length}.");
                }

                chains.Add(planned with { Witnesses = [.. witnesses.OrderBy(static witness => witness.AlongMm)] });
            }
            catch (Exception ex) when (ex is InvalidOperationException or Autodesk.Revit.Exceptions.InvalidOperationException or Autodesk.Revit.Exceptions.ArgumentException)
            {
                unread++;
                LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Warning, nameof(DimensionTextLayoutSession), $"Measurement unread: #{planned.TraceId}, dimension {planned.DimensionId}.", ex);
            }
        }

        if (unreadDetails.Count > 0)
        {
            string details = string.Join(Environment.NewLine, unreadDetails);
            LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Warning, nameof(DimensionTextLayoutSession), "Measurements unread:" + Environment.NewLine + details, null);
        }

        return ([.. chains], unread);
    }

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

    internal bool CaptureTextPositions()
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
            RegisterSegmentLabels(chain.Dimension, chain.TextAxes, layoutSegments, handles, chain.Landed);
            if (chain.Landed is ChainFact landed)
            {
                calibration.RecordChainComparison(
                    landed.TraceId,
                    PlanTextForecast.BuildLabels(landed, Metrics.GetForType(chain.Dimension.DimensionType)),
                    [.. _pending.Skip(placed).Select(static pending => pending.Label)]);
            }
        }

        if (skippedLabels > 0)
        {
            LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Warning, nameof(DimensionTextLayoutSession), $"Layout: skipped {skippedLabels} labels in {skippedChains} dimensions - TextPosition or Value unavailable.", null);
        }

        if (calibration.Chains > 0)
        {
            LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Information, nameof(DimensionTextLayoutSession), calibration.DescribeResults(), null);
        }

        return skippedLabels == 0;
    }

    internal LabelLayoutResult CalculateTextLayout()
    {
        if (_pending.Count == 0)
        {
            return new LabelLayoutResult([], 0, []);
        }

        IReadOnlyList<LayoutLabel> labels = _pending.ConvertAll(item => item.Label);
        IReadOnlyList<IReadOnlyList<LabelQuad>> obstacles = _pending.ConvertAll(item => item.Obstacles.Frames);
        if (_forecast?.Layout is { } forecast)
        {
            var actual = new LabelLayoutReuse.Actual(labels, obstacles, _created.Count, ReadAcceptedMeasurements, ReadLabelTraceIds);
            var attempt = LabelLayoutReuse.TryReuseForecast(forecast, actual);
            if (attempt.Layout is { } reused)
            {
                _solveCost = "reused forecast";
                LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Information, nameof(DimensionTextLayoutSession), "Text layout: reused verified forecast.", null);
                return reused;
            }

            LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Information, nameof(DimensionTextLayoutSession),
                attempt.InputsMatch ? "Text layout: forecast references changed; recalculating."
                    : "Text layout: forecast inputs changed; recalculating.", null);
        }
        (int queries, double roomMs) = (_preparation!.RoomQueries, _preparation!.RoomMs);
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(labels, obstacles, chainLines: _chainLines);
        _solveCost = DescribeLayoutCost(result.ObstacleHits, result.PlacedConflictChecks, result.CandidateCount, _preparation!.RoomQueries - queries, _preparation!.RoomMs - roomMs);
        return result;
    }

    private IEnumerable<int?> ReadLabelTraceIds()
    {
        var byDimension = _created.ToDictionary(static chain => chain.Dimension.Id, static chain => chain.Landed?.TraceId ?? 0);
        return _pending.Select(pending => byDimension.TryGetValue(pending.Dimension.Id, out int trace) ? (int?)trace : null);
    }

    private static string DescribeLayoutCost(long obstacleHits, long placedChecks, long candidates, int roomQueries, double roomMs) =>
        $"obstacle hits {obstacleHits}, text checks {placedChecks}, candidates {candidates}, " +
        $"room queries {roomQueries} ({roomMs.ToString("0", CultureInfo.InvariantCulture)} ms)";

    internal ConflictReport BuildConflictReport(LabelLayoutResult result)
    {
        Dictionary<ElementId, int> traces = _created.GroupBy(static chain => chain.Dimension.Id).ToDictionary(static group => group.Key, static group => group.First().Landed?.TraceId ?? 0);
        List<LabelCandidate> snapshots = _pending.ConvertAll(static pending => pending.Snapshot);
        return LabelGeometry.BuildConflictReport(
            _pending.ConvertAll(static pending => pending.Label),
            snapshots,
            LabelForecast.BuildCandidates(result.Plans, snapshots),
            (i, candidate) => LabelGeometry.CountObstacleHits(candidate.Frame, _pending[i].Obstacles.Frames) + LabelGeometry.CountDimensionLineHits(_pending[i].Label.ChainId, candidate, _chainLines),
            i => traces.TryGetValue(_pending[i].Dimension.Id, out int trace) ? trace : 0,
            i => i < result.Placements.Length && result.Placements[i] is not null,
            i => _pending[i].Obstacles.Entries,
            result.Traces);
    }

    internal LabelViewApplyResult ApplyTextPositions(LabelLayoutResult result)
    {
        if (_pending.Count == 0)
        {
            return LabelApply.SummarizeResults([], abortTransaction: false);
        }

        LabelViewApplyResult applied = LabelApply.ApplyPlannedPositions(result.Plans, GetOriginalPosition, TryWriteTextPosition);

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
        string body = "## Text layout (" + _pending.Count + ")\n" + message;
        if (logLayoutDetail && LogManager.IsEnabled(LogLevel.Debug))
        {
            body += "\n" + string.Join("\n", DescribeLayoutDecisions(result));
        }

        LogManager.ResolveLogger().Write(
            DateTime.Now,
            level,
            nameof(DimensionTextLayoutSession),
            body,
            null);
        return applied;
    }

    private IEnumerable<string> DescribeLayoutDecisions(LabelLayoutResult result)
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
        string role = $"{trace.Role.Kind} along={trace.Role.AlongPreference}" + (trace.Role.StackGroupId > 0 ? $" stack={trace.Role.StackGroupId}" : string.Empty);
        bool fitAlong = LabelClassifier.FitsOnSegment(label)
            && chosen is not null
            && chosen.Row == 0
            && Math.Abs(chosen.AlongShift) > LabelLayoutConfig.GeometryTolerance;
        string place = chosen is null
            ? "no space, default position"
            : DescribeSlot(chosen) + (fitAlong ? " moved along" : string.Empty);
        string neighbors = fitAlong ? DescribeNeighbors(i, placements) : string.Empty;
        string swap = trace.SwappedWith < 0 ? string.Empty : $"; swapped with {FormatNumber(trace.SwappedWith)}";
        string rejected = string.Empty;
        if (trace.Rejected.Count > 0)
        {
            string shown = trace.RejectedCount > trace.Rejected.Count
                ? $" ({trace.Rejected.Count}/{trace.RejectedCount})"
                : string.Empty;
            PendingText pending = _pending[i];
            rejected = $"; rejects{shown}: " + string.Join(", ", trace.Rejected.ConvertAll(item =>
            {
                string blocker = item.Blocker < 0
                    ? "obstacle " + LabelTrace.DescribeObstacles(item.Candidate.Frame, pending.Obstacles.Entries) + DescribeChainLines(label.ChainId, item.Candidate)
                    : "text " + FormatNumber(item.Blocker);
                return $"{DescribeSlot(item.Candidate)} {blocker}";
            }));
        }

        if (trace.SwapRejected is { Count: > 0 } swapRejected)
        {
            rejected += "; swap rejects: " + string.Join(", ", swapRejected.ConvertAll(item =>
            {
                // shortcut: partner obstacles are described with this label's obstacle list.
                string owner = item.Far ? "partner " : string.Empty;
                string blocker = item.Room ? "room"
                    : item.Blocker >= 0 ? "text " + FormatNumber(item.Blocker)
                    : "obstacle " + LabelTrace.DescribeObstacles(item.Candidate.Frame, _pending[i].Obstacles.Entries) + DescribeChainLines(label.ChainId, item.Candidate);
                return $"{owner}{DescribeSlot(item.Candidate)} {blocker}";
            }));
        }

        return $"Text {FormatNumber(i)} {segMm:0} mm wide {widthMm:0} mm {label.CharCount} chars {role}: {place}{neighbors}{swap}; rejected: obstacle {trace.ByObstacle}, text {trace.ByPlaced} (own chain {trace.ByPlaced - trace.ByOtherChain}, other chains {trace.ByOtherChain}), probes {trace.Probes}{rejected}";
    }

    // Mirrors LabelBatchLayout.IsDimensionLineClear so empty "obstacle" rejects name the blocking line.
    private string DescribeChainLines(int ownChainId, LabelCandidate candidate)
    {
        IEnumerable<string> names = _chainLines
            .Where(line => !(line.ChainId == ownChainId && candidate.Row == 0 && candidate.Side > 0) && candidate.Frame.Intersects(line.Frame))
            .Select(line => "dimension line " + (_pending.FirstOrDefault(p => p.Label.ChainId == line.ChainId)?.Dimension.Id.ToString() ?? "chain " + line.ChainId)
                + (line.ChainId == ownChainId ? " (own)" : string.Empty))
            .Distinct();
        string text = string.Join(" / ", names);
        return text.Length == 0 ? string.Empty : " " + text;
    }

    private string FormatNumber(int pendingIndex) => $"{_pending[pendingIndex].Dimension.Id}[{_pending[pendingIndex].Label.Sequence}]";

    private static string DescribeAlongShift(LabelCandidate candidate) =>
        $"shift {UnitManager.FootToMm(candidate.AlongShift):+0;-0;0} mm";

    private static string DescribeSlot(LabelCandidate candidate) =>
        $"row{candidate.Row} step{candidate.Step} {(candidate.Side > 0 ? "own" : "reverse")} {DescribeAlongShift(candidate)}{(candidate.OutOfRoom != 0 ? " outside room" : string.Empty)}";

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
            string shift = slot is null ? "no space" : DescribeAlongShift(slot);
            parts.Add($"[{neighbor}] {UnitManager.FootToMm(_pending[j].Label.Length):0} mm {shift}");
        }

        return parts.Count == 0 ? string.Empty : "; neighbors: " + string.Join(", ", parts);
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

        LabelTrace[] blocked = [.. (result.Traces ?? []).Where((_, i) => i < result.Placements.Length && result.Placements[i] is null)];
        string reasons = blocked.Length == 0
            ? string.Empty
            : $" (rejects: obstacle {blocked.Sum(static t => t.ByObstacle)}, own chain {blocked.Sum(static t => t.ByPlaced - t.ByOtherChain)}, other chains {blocked.Sum(static t => t.ByOtherChain)})";
        return $"Moved: {writes}; not placed: {applied.UnresolvedCount}{reasons}.";
    }

    private void RegisterSegmentLabels(Dimension dimension, TextLayoutChainAxes context, List<TextLayoutSegment> layoutSegments, List<DimensionSegment?> handles, ChainFact? landed)
    {
        if (layoutSegments.Count == 0)
        {
            return;
        }

        XYZ along = VectorHelper.CanonicalPlanAxis(context.Along);
        XYZ normal = context.ShiftNormal.IsZeroLength() ? XYZ.BasisZ.CrossProduct(along) : context.ShiftNormal.Normalize();
        LabelObstacles obstacles = CollectObstacles(along);
        int chainId = _pending.Count == 0 ? 0 : _pending[^1].Label.ChainId + 1;
        if (landed is not null)
        {
            LabelQuad lineQuad = LabelGeometry.CreateDimensionLineQuad(
                landed.AlongMinMm,
                landed.AlongMaxMm,
                landed.PerpMm,
                landed.Dx,
                landed.Dy,
                DimensionThresholds.DimensionLineOverhangMm);
            _chainLines.Add(new ChainDimensionLine(chainId, lineQuad));
        }
        else if (DimensionCopySourceReader.ReadPlainLine(dimension) is { } line)
        {
            double overhangFt = UnitManager.MmToFoot(DimensionThresholds.DimensionLineOverhangMm);
            XYZ mid = (line.Start + line.End) * 0.5;
            LabelQuad lineQuad = LabelGeometry.CreateDimensionLineQuad(
                new LabelPoint(mid.X, mid.Y),
                new LabelPoint(line.Direction.X, line.Direction.Y),
                line.Length * 0.5,
                overhangFt);
            _chainLines.Add(new ChainDimensionLine(chainId, lineQuad));
        }

        var alongPoint = new LabelPoint(along.X, along.Y);
        List<LabelPoint> textPositions = layoutSegments.ConvertAll(segment => new LabelPoint(segment.TextPosition.X, segment.TextPosition.Y));

        int[] order = LabelChainKeys.OrderByAlong(textPositions, alongPoint);
        string chainKey = LabelChainKeys.BuildFromSource(dimension.UniqueId, alongPoint, textPositions, order);
        _document = dimension.Document;
        LabelMetrics typeMetrics = Metrics.GetForType(dimension.DimensionType);
        TextLayoutSegmentData[] segments = [.. order.Select(index =>
        {
            XYZ origin = handles[index] is { } handle ? handle.Origin : dimension.Origin;
            TextLayoutSegment layout = layoutSegments[index];
            return new TextLayoutSegmentData(layout.Length, new LabelPoint(origin.X, origin.Y), textPositions[index], typeMetrics.WithVisibleTextWidth(layout.Text), layout.Text.CharCount);
        })];
        TextLayoutPreparation<ElementId> preparation = GetPreparation(_document);
        var chain = new TextLayoutPreparation<ElementId>.Chain(_pending.Count, chainId, chainKey, alongPoint, new LabelPoint(normal.X, normal.Y));
        (List<LayoutLabel> labels, ElementId?[] homes) = preparation.Prepare(chain, segments);
        for (int sequence = 0; sequence < labels.Count; sequence++)
        {
            LabelCandidate snapshot = LabelCandidates.CreateDefaultCandidate(labels[sequence]);
            var pending = new PendingText(dimension, handles[order[sequence]], labels[sequence], obstacles, snapshot, homes[sequence]) { Contour = snapshot.Frame };
            _pending.Add(pending);
            _byKey[snapshot.TextKey] = pending;
        }
    }

    internal LabelObstacles GetObstaclesForDirection(XYZ along) => CollectObstacles(VectorHelper.CanonicalPlanAxis(along));

    internal TextLayoutPreparation<ElementId> GetPreparation(Document document)
    {
        if (_preparation is null)
        {
            bool hasRooms = new FilteredElementCollector(document)
                .OfCategory(BuiltInCategory.OST_Rooms)
                .WhereElementIsNotElementType()
                .OfType<SpatialElement>()
                .Any(static room => room.Area > 0);
            _preparation = new TextLayoutPreparation<ElementId>(GetRoomIndex(), hasRooms);
        }

        return _preparation;
    }

    private static RoomPointIndex<ElementId> GetRoomIndex()
    {
        var rooms = new RoomPointIndex<ElementId>();
        foreach (KeyValuePair<ElementId, List<List<XYZ>>> room in GeometryHelper.RoomPolygons)
        {
            rooms.Add(room.Key, room.Value.Select(static loop => loop.Select(static point => new LabelPoint(point.X, point.Y))));
        }

        return rooms;
    }

    internal (int U, int C, int Unread) MeasureAppliedLayout(LabelLayoutResult result, LabelViewApplyResult applied)
    {
        List<LabelCandidate> snapshots = _pending.ConvertAll(static pending => pending.Snapshot);
        return LabelApply.MeasureAppliedLayout(snapshots, result, applied, i =>
        {
            PendingText pending = _pending[i];
            return DimensionTextPositions.TryRead(pending.Dimension, pending.Segment, out XYZ actual)
                ? new LabelPoint(actual.X, actual.Y)
                : null;
        }, (i, candidate) => LabelGeometry.CountObstacleHits(candidate.Frame, _pending[i].Obstacles.Frames) + LabelGeometry.CountDimensionLineHits(_pending[i].Label.ChainId, candidate, _chainLines));
    }

    private LabelCandidate? GetOriginalPosition(string key) => _byKey.TryGetValue(key, out PendingText? pending) ? pending.Snapshot : null;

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
            entries.Add(new LabelObstacle(outline.ToQuad(), $"saved dimension text ElementId={outline.DimensionId}"));
        }
        if (existingDimensionLines is not null)
        {
            foreach (LabelQuad line in existingDimensionLines)
            {
                entries.Add(new LabelObstacle(line, "сохранённая размерная линия"));
            }
        }
        var obstacles = new LabelObstacles(entries);
        _obstacles.Add(key, obstacles);
        return obstacles;
    }

    internal static int DrawFrame(Document doc, ViewPlan view, LabelQuad frame, double cutZ, double minLength, DebugLineHelper.PlanDebugLineAppearance appearance)
    {
        LabelPoint width = frame.Axis * frame.HalfWidth;
        LabelPoint height = frame.Up * frame.HalfHeight;
        XYZ left = AtCutElevation(frame.Center - width - height);
        XYZ right = AtCutElevation(frame.Center + width - height);
        XYZ topRight = AtCutElevation(frame.Center + width + height);
        XYZ topLeft = AtCutElevation(frame.Center - width + height);
        int createdLines = DrawSegment(doc, view, left, right, minLength, appearance);
        createdLines += DrawSegment(doc, view, right, topRight, minLength, appearance);
        createdLines += DrawSegment(doc, view, topRight, topLeft, minLength, appearance);
        createdLines += DrawSegment(doc, view, topLeft, left, minLength, appearance);
        return createdLines;

        XYZ AtCutElevation(LabelPoint point) => new(point.X, point.Y, cutZ);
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
