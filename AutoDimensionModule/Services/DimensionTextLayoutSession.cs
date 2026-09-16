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
    private static readonly Color _placedOutlineColor = new(0, 200, 0);
    private readonly List<Outline> _placedOutlines = [];
    private readonly List<PendingText> _pending = [];
    private readonly Dictionary<LabelPoint, IReadOnlyList<LabelBox>> _obstacles = [];
    private readonly DimensionLabelMetrics _metrics = new(viewScale);
    private readonly HashSet<int> _unresolved = [];
    private readonly HashSet<int> _failedWrites = [];
    private int _chainCount;
    private sealed record PendingText(Dimension Dimension, DimensionSegment? Segment, LayoutLabel Label, TextGlyphMetrics Metrics, IReadOnlyList<LabelBox> Obstacles);
    internal int UnresolvedCount => _unresolved.Count;

    internal void Place(Dimension dimension, TextLayoutChainAxes context, List<TextLayoutSegment> layoutSegments, List<DimensionSegment?> handles)
    {
        if (layoutSegments.Count == 0)
        {
            return;
        }

        XYZ along = VectorHelper.CanonicalPlanAxis(context.Along);
        XYZ normal = context.Perpendicular.IsZeroLength() ? XYZ.BasisZ.CrossProduct(along) : context.Perpendicular.Normalize();
        IReadOnlyList<LabelBox> obstacles = CollectObstacles(along);
        int chainId = _chainCount++;
        for (int index = 0; index < layoutSegments.Count; index++)
        {
            DimensionSegment? segment = handles[index];
            TextGlyphMetrics metrics = _metrics.Resolve(dimension, segment);
            XYZ origin = segment is null ? dimension.Origin : segment.Origin;
            double fitClearance = LabelLayoutConfig.SheetMmToModelFt(LabelLayoutConfig.FitClearanceSheetMm, viewScale);
            double terminalGap = LabelLayoutConfig.SheetMmToModelFt(LabelLayoutConfig.TerminalGapSheetMm, viewScale);
            var label = new LayoutLabel(_pending.Count, chainId, index, layoutSegments[index].Length, new LabelPoint(origin.X, origin.Y), new LabelPoint(layoutSegments[index].Center.X, layoutSegments[index].Center.Y), new LabelPoint(along.X, along.Y), new LabelPoint(normal.X, normal.Y), metrics.Width, metrics.Height, metrics.BottomOffset, fitClearance, terminalGap);
            _pending.Add(new PendingText(dimension, segment, label, metrics, obstacles));
        }
    }

    internal void Complete()
    {
        if (_pending.Count == 0)
        {
            return;
        }

        var actual = new LabelCandidate[_pending.Count];
        var solveTime = new Stopwatch();
        long nodes = 0;
        int limitedGroups = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            List<PendingText> active = _pending.Where(item => !_failedWrites.Contains(item.Label.Id)).ToList();
            IReadOnlyList<LayoutLabel> labels = active.ConvertAll(item => item.Label);
            IReadOnlyList<IReadOnlyList<LabelBox>> obstacles = RepairObstacles(active, actual);
            var budget = TimeSpan.FromMilliseconds(Math.Max(0, 500 - solveTime.Elapsed.TotalMilliseconds));
            solveTime.Start();
            LabelLayoutResult result = LabelBatchLayout.Run(labels, obstacles, budget);
            solveTime.Stop();
            nodes += result.VisitedNodes;
            limitedGroups += result.LimitedGroups;
            int failedBefore = _failedWrites.Count;
            for (int index = 0; index < active.Count; index++)
            {
                PendingText pending = active[index];
                ApplyDecision(pending, result.Placements[index], actual, pass);
            }

            if (_failedWrites.Count == failedBefore)
            {
                break;
            }
        }

        ValidateActual(actual);
        foreach (PendingText pending in _pending)
        {
            LabelPoint position = actual[pending.Label.Id].Position;
            XYZ point = new(position.X, position.Y, hosts.CutElevation);
            XYZ along = new(pending.Label.Along.X, pending.Label.Along.Y, 0);
            RegisterPlacedOutline(pending.Metrics.CreateProxyOutline(point, along));
        }

        string message = $"Раскладка: {_pending.Count} текстов, {solveTime.Elapsed.TotalMilliseconds:F1} мс расчёта, {nodes} узлов поиска, {limitedGroups} групп с лимитом, {_unresolved.Count} текстов требуют проверки.";
        LogManager.ResolveLogger().Write(DateTime.Now, _unresolved.Count > 0 ? LogLevel.Warning : LogLevel.Information, nameof(DimensionTextLayoutSession), message, null);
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

    private IReadOnlyList<IReadOnlyList<LabelBox>> RepairObstacles(List<PendingText> active, LabelCandidate[] actual)
    {
        var cache = new Dictionary<IReadOnlyList<LabelBox>, IReadOnlyList<LabelBox>>();
        var result = new List<IReadOnlyList<LabelBox>>(active.Count);
        foreach (PendingText pending in active)
        {
            if (!cache.TryGetValue(pending.Obstacles, out IReadOnlyList<LabelBox>? obstacles))
            {
                var combined = new List<LabelBox>(pending.Obstacles);
                foreach (int failed in _failedWrites)
                {
                    combined.Add(actual[failed].Envelope);
                }

                cache.Add(pending.Obstacles, obstacles = combined);
            }

            result.Add(obstacles);
        }

        return result;
    }

    private void ApplyDecision(PendingText pending, LabelCandidate? candidate, LabelCandidate[] actual, int pass)
    {
        int id = pending.Label.Id;
        LabelCandidate intended = candidate ?? (pass > 0 ? actual[id] : null) ?? LabelCandidates.Default(pending.Label);
        bool written = candidate is null || Write(pending, intended, pass > 0);
        bool read = DimensionTextPositions.TryRead(pending.Dimension, pending.Segment, out XYZ point);
        LabelPoint position = read ? new LabelPoint(point.X, point.Y) : intended.Position;
        LabelPoint delta = position - intended.Position;
        actual[id] = intended with
        {
            Position = position,
            Box = new LabelBox(intended.Box.MinX + delta.X, intended.Box.MinY + delta.Y, intended.Box.MaxX + delta.X, intended.Box.MaxY + delta.Y),
            Elbow = intended.Elbow + delta,
            End = intended.End + delta,
        };
        if (!written || !read || (candidate is not null && delta.Length > 1e-5))
        {
            _ = _failedWrites.Add(id);
            _ = _unresolved.Add(id);
            if (!read)
            {
                actual[id] = actual[id] with
                {
                    Box = actual[id].Box.Union(LabelCandidates.Default(pending.Label).Box)
                };
            }
        }
        else
        {
            if (candidate is null)
            {
                _ = _unresolved.Add(id);
            }
            else
            {
                _ = _unresolved.Remove(id);
            }
        }
    }

    private bool Write(PendingText pending, LabelCandidate candidate, bool repair)
    {
        if (!candidate.HasLeader && !repair)
        {
            return true;
        }

        return TransactionHelper.TrySubTransaction(pending.Dimension.Document, () =>
        {
            if (!candidate.HasLeader)
            {
                return TextShiftHelper.TryResetTextPosition(pending.Dimension, pending.Segment);
            }

            XYZ position = new(candidate.Position.X, candidate.Position.Y, hosts.CutElevation);
            return TextShiftHelper.TrySetTextPosition(pending.Dimension, pending.Segment, position, requiresLeader: true);
        });
    }

    private void ValidateActual(LabelCandidate[] actual)
    {
        double cellSize = Math.Max(1e-6, _pending[0].Label.Height * 8);
        var texts = new LabelSpatialIndex(cellSize);
        var obstacleIndices = new Dictionary<IReadOnlyList<LabelBox>, LabelSpatialIndex>();
        int checks = 0;
        for (int index = 0; index < actual.Length; index++)
        {
            int id = index;
            LabelCandidate candidate = actual[id];
            bool finished = texts.Visit(candidate.Envelope, other =>
            {
                if (LabelGeometry.Conflicts(candidate, actual[other]))
                {
                    _ = _unresolved.Add(id);
                    _ = _unresolved.Add(other);
                }

                return ++checks < 1_000_000;
            });
            if (!finished)
            {
                _unresolved.UnionWith(Enumerable.Range(0, actual.Length));
                break;
            }

            texts.Add(id, candidate.Envelope);
            IReadOnlyList<LabelBox> obstacles = _pending[id].Obstacles;
            if (!obstacleIndices.TryGetValue(obstacles, out LabelSpatialIndex? obstacleIndex))
            {
                obstacleIndex = new LabelSpatialIndex(cellSize);
                for (int obstacle = 0; obstacle < obstacles.Count; obstacle++)
                {
                    obstacleIndex.Add(obstacle, obstacles[obstacle]);
                }

                obstacleIndices.Add(obstacles, obstacleIndex);
            }

            _ = obstacleIndex.Visit(candidate.Envelope, obstacle =>
            {
                if (!LabelGeometry.IntersectsObstacle(candidate, obstacles[obstacle]))
                {
                    return true;
                }

                _ = _unresolved.Add(id);
                return false;
            });
        }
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
        DebugLineHelper.PlanDebugLineAppearance appearance = DebugLineHelper.CreateAppearance(doc, PlacedOutlineName, _placedOutlineColor);
        foreach (Outline outline in _placedOutlines)
        {
            XYZ[] corners = PlanOutline.Corners(outline, cutZ);
            for (int idx = 0; idx < corners.Length; idx++)
            {
                XYZ start = corners[idx];
                XYZ end = corners[(idx + 1) % corners.Length];
                if (start.DistanceTo(end) < minLength)
                {
                    continue;
                }

                var edge = Line.CreateBound(start, end);
                DebugLineHelper.TryDraw(doc, view, edge, appearance);
            }
        }
    }
}
