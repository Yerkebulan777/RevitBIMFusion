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
    bool verifyRooms = false)
{
    private const int ProbeSampleStep = 50;
    private readonly List<(LabelPoint Point, ElementId? Indexed, bool Segment)> _roomSamples = [];
    private Document? _document;

    private readonly List<CreatedChain> _created = [];
    private readonly List<PendingText> _pending = [];
    private readonly Dictionary<LabelPoint, LabelObstacles> _obstacles = [];
    private readonly Dictionary<string, PendingText> _byKey = [];
    private RoomPointIndex<ElementId>? _rooms;
    private readonly Dictionary<(ElementId Home, double X, double Y), bool> _nearRoom = [];
    private bool? _hasRooms;

    private readonly System.Diagnostics.Stopwatch _roomQueryTime = new();
    private int _roomQueries;
    private string _solveCost = string.Empty;

    internal DimensionTextMetrics Metrics { get; } = new(viewScale);

    private static readonly (double X, double Y)[] RoomProbes = [.. Enumerable.Range(0, 8).Select(static i =>
        (Math.Cos(Math.PI / 4 * i), Math.Sin(Math.PI / 4 * i)))];

    private readonly record struct ConfirmedLabel(LabelCandidate Placement, bool Applied, double MismatchMm, bool Unread);

    private sealed record CreatedChain(Dimension Dimension, TextLayoutChainAxes TextAxes, ChainFact? Landed);
    private sealed record PendingText(Dimension Dimension, DimensionSegment? Segment, LayoutLabel Label, LabelObstacles Obstacles, LabelCandidate Snapshot, ElementId? Home)
    {
        internal LabelQuad Contour { get; set; }
    }

    internal void RegisterCreatedDimension(Dimension dimension, TextLayoutChainAxes textAxes, ChainFact? landed = null) => _created.Add(new CreatedChain(dimension, textAxes, landed));

    internal IEnumerable<ChainFact> Landed => _created.Select(static chain => chain.Landed).OfType<ChainFact>();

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

    internal void CaptureTextPositions()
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
            RegisterSegmentLabels(chain.Dimension, chain.TextAxes, layoutSegments, handles);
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
            LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Warning, nameof(DimensionTextLayoutSession), $"Раскладка: пропущено {skippedLabels} подписей в {skippedChains} размерах — недоступны TextPosition или Value.", null);
        }

        if (calibration.Chains > 0)
        {
            LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Information, nameof(DimensionTextLayoutSession), calibration.DescribeResults(), null);
        }
    }

    internal LabelLayoutResult CalculateTextLayout()
    {
        if (_pending.Count == 0)
        {
            return new LabelLayoutResult([], 0, []);
        }

        IReadOnlyList<LayoutLabel> labels = _pending.ConvertAll(item => item.Label);
        IReadOnlyList<IReadOnlyList<LabelQuad>> obstacles = _pending.ConvertAll(item => item.Obstacles.Frames);
        (int queries, double roomMs) = (_roomQueries, _roomQueryTime.Elapsed.TotalMilliseconds);
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(labels, obstacles);
        _solveCost = DescribeLayoutCost(result.ObstacleChecks, result.PlacedConflictChecks, result.CandidateCount, _roomQueries - queries, _roomQueryTime.Elapsed.TotalMilliseconds - roomMs);
        return result;
    }

    private static string DescribeLayoutCost(long obstacleRejects, long placedChecks, long candidates, int roomQueries, double roomMs) =>
        $"отказов по препятствию {obstacleRejects}, проверок с текстом {placedChecks}, кандидатов {candidates}, " +
        $"запросов помещения {roomQueries} ({roomMs.ToString("0", CultureInfo.InvariantCulture)} мс)";

    internal void MeasureBandLayoutDurations()
    {
        var bands = _pending
            .Select(static (pending, index) => (pending, index))
            .GroupBy(static item => item.pending.Label.ChainId)
            .GroupBy(static chain => (
                Room: chain.GroupBy(static item => item.pending.Home is { } home ? ElementIdHelper.GetRaw(home) : -1)
                    .OrderByDescending(static room => room.Count())
                    .ThenBy(static room => room.Key)
                    .First().Key,
                Axis: Math.Abs(chain.First().pending.Label.Along.X) >= Math.Abs(chain.First().pending.Label.Along.Y) ? "H" : "V"))
            .Select(static band => (band.Key, Indexes: band.SelectMany(static chain => chain).Select(static item => item.index).ToArray()))
            .ToList();
        if (bands.Count == 0)
        {
            return;
        }

        var times = new List<(double Ms, string Band, int Labels, int Unresolved)>(bands.Count);
        var stopwatch = new System.Diagnostics.Stopwatch();
        (int queries, double roomMs) = (_roomQueries, _roomQueryTime.Elapsed.TotalMilliseconds);
        long obstacleRejects = 0, placedChecks = 0, candidates = 0;
        foreach (var band in bands)
        {
            IReadOnlyList<LayoutLabel> labels = Array.ConvertAll(band.Indexes, index => _pending[index].Label);
            IReadOnlyList<IReadOnlyList<LabelQuad>> obstacles = Array.ConvertAll(band.Indexes, index => (IReadOnlyList<LabelQuad>)_pending[index].Obstacles.Frames);
            stopwatch.Restart();
            LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(labels, obstacles);
            stopwatch.Stop();
            obstacleRejects += result.ObstacleChecks;
            placedChecks += result.PlacedConflictChecks;
            candidates += result.CandidateCount;
            string name = (band.Key.Room < 0 ? "вне помещений" : band.Key.Room.ToString(CultureInfo.InvariantCulture)) + "/" + band.Key.Axis;
            times.Add((stopwatch.Elapsed.TotalMilliseconds, name, labels.Count, result.UnresolvedCount));
        }

        double[] sorted = [.. times.Select(static time => time.Ms).OrderBy(static ms => ms)];
        double CalculatePercentile(double share) => sorted[Math.Max(0, (int)Math.Ceiling(share * sorted.Length) - 1)];
        string slowest = string.Join("; ", times.OrderByDescending(static time => time.Ms).Take(5)
            .Select(static time => $"{time.Band} {FormatDuration(time.Ms)} мс ({time.Labels} подп., не разложено {time.Unresolved})"));
        string message = $"Раскладка по полосам (к шагу 1): полос {times.Count}, подписей {times.Sum(static time => time.Labels)}, " +
            $"не разложено {times.Sum(static time => time.Unresolved)}; мс на полосу: медиана {FormatDuration(CalculatePercentile(0.5))}, p90 {FormatDuration(CalculatePercentile(0.9))}, " +
            $"макс {FormatDuration(sorted[^1])}, сумма {FormatDuration(sorted.Sum())}; самые медленные: {slowest}";
        LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Information, nameof(DimensionTextLayoutSession), message, null);
        string bandCost = DescribeLayoutCost(obstacleRejects, placedChecks, candidates, _roomQueries - queries, _roomQueryTime.Elapsed.TotalMilliseconds - roomMs);
        LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Information, nameof(DimensionTextLayoutSession), $"Стоимость раскладки: весь вид — {_solveCost}; сумма полос — {bandCost}", null);

        static string FormatDuration(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);
    }

    internal ConflictReport BuildConflictReport(LabelLayoutResult result)
    {
        Dictionary<ElementId, int> traces = _created.GroupBy(static chain => chain.Dimension.Id).ToDictionary(static group => group.Key, static group => group.First().Landed?.TraceId ?? 0);
        List<LabelCandidate> snapshots = _pending.ConvertAll(static pending => pending.Snapshot);
        return LabelGeometry.BuildConflictReport(
            _pending.ConvertAll(static pending => pending.Label),
            snapshots,
            LabelForecast.BuildCandidates(result.Plans, snapshots),
            (i, candidate) => LabelGeometry.CountObstacleHits(candidate.Frame, _pending[i].Obstacles.Frames),
            i => traces.TryGetValue(_pending[i].Dimension.Id, out int trace) ? trace : 0,
            i => i < result.Placements.Length && result.Placements[i] is not null,
            i => _pending[i].Obstacles.Entries,
            result.Traces);
    }

    internal LabelQuad[] ForecastTextFrames(LabelLayoutResult result) =>
        LabelForecast.BuildFrames(result.Plans, _pending.ConvertAll(static pending => pending.Snapshot));

    internal Dictionary<ElementId, List<LabelFact>> CollectLabelFacts(LabelLayoutResult result, LabelViewApplyResult applied)
    {
        var facts = new Dictionary<ElementId, List<LabelFact>>();
        ConfirmedLabel[] confirmed = ReadAppliedLabels(result, applied);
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
            (LabelCandidate placement, bool isApplied, double mismatchMm, bool unread) = confirmed[i];
            LabelFact fact = LabelFact.FromLayout(
                pending.Snapshot,
                isApplied ? placement : chosen,
                isApplied,
                trace?.RejectedCount ?? 0,
                trace?.ByObstacle ?? 0,
                trace?.ByPlaced ?? 0,
                mismatchMm,
                unread);
            LabelQuad frame = fact.Placement!.Frame;
            chain.Add(fact with { ObstacleConflicts = LabelGeometry.CountObstacleHits(frame, pending.Obstacles.Frames) });
        }

        return facts;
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
        string body = "## Раскладка текста (" + _pending.Count + ")\n" + message;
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
        string role = $"{trace.Role.Kind} к={trace.Role.AlongPreference}" + (trace.Role.StackGroupId > 0 ? $" столбик={trace.Role.StackGroupId}" : string.Empty);
        bool fitAlong = LabelClassifier.FitsOnSegment(label)
            && chosen is not null
            && chosen.Row == 0
            && Math.Abs(chosen.AlongShift) > LabelLayoutConfig.GeometryTolerance;
        string place = chosen is null
            ? "места нет, штатная позиция"
            : DescribeSlot(chosen) + (fitAlong ? " уехал вдоль" : string.Empty);
        string neighbors = fitAlong ? DescribeNeighbors(i, placements) : string.Empty;
        string swap = trace.SwappedWith < 0 ? string.Empty : $"; обмен с {FormatNumber(trace.SwappedWith)}";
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
                    : "текст " + FormatNumber(item.Blocker);
                return $"{DescribeSlot(item.Candidate)} {blocker}";
            }));
        }

        return $"Текст {FormatNumber(i)} {segMm:0}мм шир{widthMm:0}мм {label.CharCount}зн {role}: {place}{neighbors}{swap}; отклонено: препятствие {trace.ByObstacle}, текст {trace.ByPlaced} (своя цепочка {trace.ByPlaced - trace.ByOtherChain}, соседние {trace.ByOtherChain}){rejected}";
    }

    private string FormatNumber(int pendingIndex) => $"{_pending[pendingIndex].Dimension.Id}[{_pending[pendingIndex].Label.Sequence}]";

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

        LabelTrace[] blocked = [.. (result.Traces ?? []).Where((_, i) => i < result.Placements.Length && result.Placements[i] is null)];
        string reasons = blocked.Length == 0
            ? string.Empty
            : $" (отказы: препятствие {blocked.Sum(static t => t.ByObstacle)}, своя цепочка {blocked.Sum(static t => t.ByPlaced - t.ByOtherChain)}, соседние цепочки {blocked.Sum(static t => t.ByOtherChain)})";
        return $"Перемещено: {writes}; не размещено: {applied.UnresolvedCount}{reasons}.";
    }

    private void RegisterSegmentLabels(Dimension dimension, TextLayoutChainAxes context, List<TextLayoutSegment> layoutSegments, List<DimensionSegment?> handles)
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
        string chainKey = LabelChainKeys.BuildFromSource(dimension.UniqueId, alongPoint, textPositions, order);
        _document = dimension.Document;
        LabelMetrics typeMetrics = Metrics.GetForType(dimension.DimensionType);
        SegmentText[] segments = [.. order.Select(index =>
        {
            XYZ origin = handles[index] is { } handle ? handle.Origin : dimension.Origin;
            TextLayoutSegment layout = layoutSegments[index];
            return new SegmentText(layout.Length, new LabelPoint(origin.X, origin.Y), textPositions[index], typeMetrics.WithVisibleTextWidth(layout.Text), layout.Text.CharCount);
        })];
        (List<LayoutLabel> labels, ElementId?[] homes) = BuildLabels(_document, _pending.Count, chainId, chainKey, alongPoint, new LabelPoint(normal.X, normal.Y), segments, sampleSegments: true);
        for (int sequence = 0; sequence < labels.Count; sequence++)
        {
            LabelCandidate snapshot = LabelCandidates.CreateDefaultCandidate(labels[sequence]);
            var pending = new PendingText(dimension, handles[order[sequence]], labels[sequence], obstacles, snapshot, homes[sequence]) { Contour = snapshot.Frame };
            _pending.Add(pending);
            _byKey[snapshot.TextKey] = pending;
        }
    }

    private readonly record struct SegmentText(double Length, LabelPoint Origin, LabelPoint Text, LabelMetrics Metrics, int CharCount);

    private (List<LayoutLabel> Labels, ElementId?[] Homes) BuildLabels(
        Document document, int firstId, int chainId, string chainKey, LabelPoint along, LabelPoint normal, IReadOnlyList<SegmentText> segments, bool sampleSegments)
    {
        ElementId?[] homes = [.. segments.Select(segment => FindRoomAtPoint(segment.Origin, segment: sampleSegments))];
        bool[] inRoom = [.. homes.Select(static home => home is not null)];
        int[] order = [.. Enumerable.Range(0, segments.Count)];
        bool hasRooms = HasPlacedRooms(document);
        var labels = new List<LayoutLabel>(segments.Count);
        for (int sequence = 0; sequence < segments.Count; sequence++)
        {
            SegmentText segment = segments[sequence];
            ElementId? home = homes[sequence];
            AlongDirection roomAlong = AlongDirection.None;
            if (home is null && hasRooms && LabelRoomAlongProbe.IsRoomNearby(inRoom, order, sequence))
            {
                (home, roomAlong) = LabelRoomAlongProbe.FindNearestRoom(
                    segment.Origin,
                    along,
                    UnitManager.MmToFoot(DimensionThresholds.ElementSearchMm),
                    UnitManager.MmToFoot(DimensionThresholds.AlongProbeStepMm) * LabelRoomAlongProbe.MaxAlongProbeMultiples,
                    point => FindRoomAtPoint(point));
                homes[sequence] = home;
            }

            labels.Add(new LayoutLabel(
                firstId + sequence,
                chainId,
                sequence,
                segment.Length,
                segment.Origin,
                segment.Text,
                along,
                normal,
                segment.Metrics.Width,
                segment.Metrics.Height,
                segment.Metrics.BottomPad,
                chainKey,
                segment.CharCount)
            {
                GlyphLift = segment.Metrics.GlyphLift,
                RoomAlong = roomAlong,
                StaysInRoom = home is not null ? point => IsNearHomeRoom(point, home)
                    : hasRooms ? null
                    : LayoutLabel.AnyPoint,
            });
        }

        return (labels, homes);
    }

    internal List<LayoutLabel> ForecastLabels(Document document, ChainFact fact, DimensionType type, XYZ shiftNormal, int firstId, int chainId)
    {
        LabelMetrics glyph = Metrics.GetForType(type);
        var along = new LabelPoint(fact.Dx, fact.Dy);
        XYZ shift = shiftNormal.IsZeroLength() ? new XYZ(-fact.Dy, fact.Dx, 0) : shiftNormal.Normalize();
        SegmentText[] segments = [.. PlanTextForecast.BuildLabels(fact, glyph).Select(label =>
            new SegmentText(label.Length, label.Origin, label.DefaultPosition, glyph.WithVisibleTextWidth(new VisibleText(label.CharCount, Overridden: false)), label.CharCount))];
        return BuildLabels(document, firstId, chainId, "plan#" + fact.TraceId, along, new LabelPoint(shift.X, shift.Y), segments, sampleSegments: false).Labels;
    }

    internal LabelObstacles GetObstaclesForDirection(XYZ along) => CollectObstacles(VectorHelper.CanonicalPlanAxis(along));

    internal (int Queries, double Ms) RoomCost => (_roomQueries, _roomQueryTime.Elapsed.TotalMilliseconds);

    internal ElementId? FindRoomAt(LabelPoint point) => FindRoomAtPoint(point);

    private bool HasPlacedRooms(Document document) =>
        _hasRooms ??= new FilteredElementCollector(document)
            .OfCategory(BuiltInCategory.OST_Rooms)
            .WhereElementIsNotElementType()
            .OfType<SpatialElement>()
            .Any(static room => room.Area > 0);

    private bool IsNearHomeRoom(LabelPoint point, ElementId home)
    {
        if (!_nearRoom.TryGetValue((home, point.X, point.Y), out bool near))
        {
            near = _nearRoom[(home, point.X, point.Y)] = ProbeNearbyRoom(point, home);
        }

        return near;
    }

    private bool ProbeNearbyRoom(LabelPoint point, ElementId home)
    {
        if (FindRoomAtPoint(point) == home)
        {
            return true;
        }

        double reach = UnitManager.MmToFoot(LabelLayoutConfig.RoomProbeMm);
        foreach ((double x, double y) in RoomProbes)
        {
            if (FindRoomAtPoint(new LabelPoint(point.X + (reach * x), point.Y + (reach * y))) == home)
            {
                return true;
            }
        }

        return false;
    }

    private ElementId? FindRoomAtPoint(LabelPoint point, bool segment = false)
    {
        _rooms ??= GetRoomIndex();
        _roomQueries++;
        _roomQueryTime.Start();
        ElementId? id = _rooms.FindRoomAt(point);
        _roomQueryTime.Stop();
        if (verifyRooms && (segment || _roomQueries % ProbeSampleStep == 0))
        {
            _roomSamples.Add((point, id, segment));
        }

        return id;
    }

    internal void VerifyRooms()
    {
        if (_document is null || _roomSamples.Count == 0)
        {
            return;
        }

        int segments = 0, segmentMisses = 0, probes = 0, probeMisses = 0, indexOnly = 0, revitOnly = 0, different = 0;
        var examples = new List<string>();
        foreach ((LabelPoint point, ElementId? indexed, bool segment) in _roomSamples)
        {
            ElementId? revit = null;
            try
            {
                revit = _document.GetRoomAtPoint(new XYZ(point.X, point.Y, hosts.CutElevation))?.Id;
            }
            catch (Autodesk.Revit.Exceptions.ArgumentException)
            {
            }

            segments += segment ? 1 : 0;
            probes += segment ? 0 : 1;
            if (indexed == revit)
            {
                continue;
            }

            segmentMisses += segment ? 1 : 0;
            probeMisses += segment ? 0 : 1;
            indexOnly += revit is null ? 1 : 0;
            revitOnly += indexed is null ? 1 : 0;
            different += indexed is not null && revit is not null ? 1 : 0;
            if (examples.Count < 8)
            {
                examples.Add($"{(segment ? "сегмент" : "проба")} ({FormatFeetAsMillimeters(point.X)}, {FormatFeetAsMillimeters(point.Y)}) индекс={FormatRoomId(indexed)} Revit={FormatRoomId(revit)}");
            }
        }

        string message = $"Сверка помещений с GetRoomAtPoint: сегментов {segments}, расхождений {segmentMisses}; " +
            $"проб {probes} (каждая {ProbeSampleStep}-я), расхождений {probeMisses}; " +
            $"только индекс {indexOnly}, только Revit {revitOnly}, разные помещения {different}" +
            (examples.Count == 0 ? string.Empty : "; примеры, мм: " + string.Join("; ", examples));
        LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Information, nameof(DimensionTextLayoutSession), message, null);

        static string FormatFeetAsMillimeters(double feet) => UnitManager.FootToMm(feet).ToString("0", CultureInfo.InvariantCulture);
        static string FormatRoomId(ElementId? id) => id is null ? "нет" : ElementIdHelper.GetRaw(id).ToString(CultureInfo.InvariantCulture);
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
        ConfirmedLabel[] labels = ReadAppliedLabels(result, applied);
        int conflicts = LabelGeometry.CountConflicts(
            [.. labels.Select(static label => label.Placement)],
            (i, candidate) => LabelGeometry.CountObstacleHits(candidate.Frame, _pending[i].Obstacles.Frames));
        int unresolved = applied.AbortTransaction
            ? labels.Where((label, i) => i >= result.Placements.Length || result.Placements[i] is not { } chosen || (chosen.Position - label.Placement.Position).Length > LabelLayoutConfig.ApplyTolerance).Count()
            : applied.UnresolvedCount;
        return (unresolved, conflicts, labels.Count(static label => label.Unread));
    }

    private ConfirmedLabel[] ReadAppliedLabels(LabelLayoutResult result, LabelViewApplyResult applied)
    {
        var appliedKeys = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < result.Plans.Count && i < applied.Components.Count; i++)
        {
            if (!applied.AbortTransaction && applied.Components[i].Status == LabelApplyStatus.AppliedValidated)
            {
                appliedKeys.UnionWith(result.Plans[i].TextKeys);
            }
        }

        var labels = new ConfirmedLabel[_pending.Count];
        for (int i = 0; i < _pending.Count; i++)
        {
            PendingText pending = _pending[i];
            LabelCandidate? chosen = i < result.Placements.Length ? result.Placements[i] : null;
            labels[i] = !appliedKeys.Contains(pending.Snapshot.TextKey) || chosen is null
                ? new ConfirmedLabel(pending.Snapshot, false, 0, false)
                : ReadAppliedPosition(pending, chosen);
        }

        return labels;
    }

    private static ConfirmedLabel ReadAppliedPosition(PendingText pending, LabelCandidate chosen)
    {
        if (!chosen.HasLeader || (chosen.Position - pending.Snapshot.Position).Length <= LabelLayoutConfig.ApplyTolerance)
        {
            return new ConfirmedLabel(chosen, true, 0, false);
        }

        if (!DimensionTextPositions.TryRead(pending.Dimension, pending.Segment, out XYZ actual))
        {
            return new ConfirmedLabel(chosen, true, 0, true);
        }

        var read = new LabelPoint(actual.X, actual.Y);
        double distance = (read - chosen.Position).Length;
        return distance <= LabelLayoutConfig.ApplyTolerance
            ? new ConfirmedLabel(chosen, true, 0, false)
            : new ConfirmedLabel(LabelForecast.WithActualPosition(chosen, read), true, UnitManager.FootToMm(distance), false);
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
            entries.Add(new LabelObstacle(outline.ToQuad(), $"сохранённый текст размера ElementId={outline.DimensionId}"));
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
