using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
using RevitUtils.Helpers;
using System.Globalization;

namespace AutoDimensionModule.Services;

internal readonly record struct TextLayoutChainAxes(XYZ Along, XYZ ShiftNormal);

internal sealed record PreparedDimensionReferences(
    List<PlanLineDimensioner.PickedFace> Faces,
    Dictionary<long, string> Miss);

internal sealed record DimensionRunContext(DimensionTextLayoutSession TextLayout, PlanViewRun Run, DimLineContext Scoring, FaceTable Faces)
{
    internal List<PlanLineDimensioner.PickedFace> FacesOf(DimLine line) => Faces.Resolve(line.ReferenceKeys);

    internal PreparedDimensionReferences ReferencesOf(DimLine line)
        => new(FacesOf(line), line.ReferenceMiss.ToDictionary(static pair => pair.Key, static pair => pair.Value));

    internal Dictionary<LabelObstacles, PlanXyIndex> ObstacleIndexes { get; } = [];
    internal Dictionary<int, double> FineMovedAxes { get; } = [];
}

internal readonly record struct DimensionPlacementRequest(
    Line Line,
    DimensionType Type,
    TextLayoutChainAxes TextAxes,
    DimLine Source,
    PreparedDimensionReferences References);

internal sealed record DimensionPlacementResult(
    List<(DimLine Source, Dimension Dimension)> Created,
    DimLine[] Lines,
    IReadOnlyDictionary<long, (int Requested, int Accepted)> Grids,
    (int Tried, int Helped) GridRetries)
{
    internal bool Complete { get; init; } = true;
    internal ChainFact[] Expected { get; init; } = [];
}

internal static class DimensionPlacement
{
    internal static DimensionPlacementResult CreateDimensionsInOrder(ViewPlan view, DimensionRunContext context, IReadOnlyList<DimLine> perimeterLines, IReadOnlyList<DimLine> roomLines)
    {
        DimensionTextLayoutSession textLayout = context.TextLayout;
        PlanViewRun run = context.Run;
        DimLineJournal.LogStageMessage(DimLineJournal.CreateDimensions, "miss: gone=element gone, level=not on GenLevel, skip=not wall or grid, curtain=curtain wall, skew=grid not parallel/perpendicular, grid=grid off, z=face off CutZ, clip=projection off segment, coplanar=same plane, noface=no faces, near=hidden by nearby face (FacePickMm), ends=both ends, ledger=given to another chain");
        (List<DimensionPlacementRequest> requests, ChainFact[] facts) = PrepareRequestsAndFacts(context, perimeterLines, roomLines);
        ChainFact[] expected = [.. facts.Select((fact, i) => fact with { TraceId = requests[i].Source.TraceId }).Where(static fact => fact.Witnesses.Count >= 2)];

        var created = new List<(DimLine Source, Dimension Dimension)>();
        bool complete = true;
        var survivors = new DimLine?[requests.Count];
        var changed = new List<DimLine>();
        var rejectedReferences = new List<string>();
        var grids = new SortedDictionary<long, (int Requested, int Accepted)>();
        (int Tried, int Helped) gridRetries = (0, 0);
        foreach (int index in DimensionAnalysis.PlacementOrder(facts))
        {
            DimensionPlacementRequest request = requests[index];
            PreparedDimensionReferences chainReferences = request.References;
            var keep = new bool[chainReferences.Faces.Count];
            for (int k = 0; k < keep.Length; k++)
            {
                keep[k] = true;
            }
            bool referencesChanged = false;
            var references = new List<Reference>(chainReferences.Faces.Count);
            for (int k = 0; k < chainReferences.Faces.Count; k++)
            {
                references.Add(chainReferences.Faces[k].Reference);
            }

            string miss = DescribeMissingReferences(chainReferences, keep);
            DimLine? source = TrimToRetainedReferences(request.Source, facts[index], keep);
            if (source is null)
            {
                DimLineJournal.LogStageMessage(DimLineJournal.Dimensions, "#" + request.Source.TraceId + " no retained faces" + miss);
                continue;
            }

            using Line? geometry = run.CreateLine(source);
            if (geometry is null)
            {
                continue;
            }

            bool extendStart = source.AlongMin == request.Source.AlongMin;
            bool extendEnd = source.AlongMax == request.Source.AlongMax;
            using Line dimensionLine = WithOverhang(geometry, extendStart, extendEnd);
            Dimension? made = PlanLineDimensioner.TryCreateDimension(view, dimensionLine, references, request.Type, source.TraceId, out bool? gridRetryHelped);
            if (references.Count >= 2 && made is null)
            {
                throw new InvalidOperationException($"Не удалось создать размер цепочки #{source.TraceId}. Изменения вида отменены.");
            }
            if (gridRetryHelped is bool helped)
            {
                gridRetries = (gridRetries.Tried + 1, gridRetries.Helped + (helped ? 1 : 0));
                DimLineJournal.LogStageMessage(DimLineJournal.CreateDimensions, "#" + request.Source.TraceId + " grid element reference: " + (helped ? "helped" : "did not help"));
            }

            complete &= references.Count < 2 || made is not null;
            HashSet<ElementId> accepted = made is null ? [] : [.. made.References.Cast<Reference>().Select(static reference => reference.ElementId)];
            // С одной ссылкой размер в Revit не отправляется — ось не запрошена и не отвергнута.
            if (references.Count >= 2)
            {
                UpdateGridStatistics(chainReferences.Faces, keep, new GridStatistics(accepted, grids));
            }

            if (made is Dimension dimension)
            {
                ExistingLinearDimensionPolicy.MarkAsAutoDimension(dimension);
                bool[] landed = GetAcceptedReferences(view.Document, chainReferences.Faces, keep, dimension, accepted);
                bool referencesRejected = !landed.SequenceEqual(keep);
                referencesChanged |= referencesRejected;
                complete &= !referencesRejected;
                if (referencesRejected)
                {
                    rejectedReferences.Add("#" + request.Source.TraceId + " NewDimension rejected " + FormatWitnesses(facts[index], k => keep[k] && !landed[k]));
                    DimLineJournal.LogStageMessage(DimLineJournal.CreateDimensions, "#" + request.Source.TraceId + " NewDimension rejected " + FormatWitnesses(facts[index], k => keep[k] && !landed[k]));
                }

                source = TrimToRetainedReferences(request.Source, facts[index], landed)!;
                textLayout.RegisterCreatedDimension(dimension, request.TextAxes, facts[index] with
                {
                    DimensionId = ElementIdHelper.GetRaw(dimension.Id),
                    TraceId = request.Source.TraceId,
                    Witnesses = [.. facts[index].Witnesses.Where((_, k) => landed[k])],
                });
                created.Add((source, dimension));
                DimLineJournal.LogCreatedDimension(request.Source, ElementIdHelper.GetRaw(dimension.Id), miss);
            }
            else if (request.Source.TraceId != 0)
            {
                DimLineJournal.LogStageMessage(DimLineJournal.CreateDimensions, "#" + request.Source.TraceId + " nodim" + miss);
            }

            survivors[index] = source;
            if (referencesChanged)
            {
                changed.Add(source);
            }
        }

        DimLineJournal.DrawReferences(view, changed, run);
        if (rejectedReferences.Count > 0)
        {
            string details = string.Join(Environment.NewLine, rejectedReferences);
            CommonUtils.Logging.LogManager.ResolveLogger().Write(DateTime.Now, Microsoft.Extensions.Logging.LogLevel.Warning, nameof(DimensionPlacement), "References rejected:" + Environment.NewLine + details, null);
        }

        return new DimensionPlacementResult(created, [.. survivors.OfType<DimLine>()], grids, gridRetries) { Complete = complete, Expected = expected };
    }

    internal static (List<DimLine> Rooms, List<DimLine> Perimeter) RemoveDuplicateSegments(DimensionRunContext context, IReadOnlyList<DimLine> perimeterLines, IReadOnlyList<DimLine> roomLines)
    {
        (List<DimensionPlacementRequest> requests, ChainFact[] facts) = PrepareRequestsAndFacts(context, perimeterLines, roomLines);
        var measurements = new RetainedLineScoreCache();
        var quality = new RetainedPlanQualityCache();
        var qualityTime = new System.Diagnostics.Stopwatch();
        int qualityLayouts = 0;
        int crowding = 0;
        ReferenceLedger.SegmentPlan plan = ReferenceLedger.BuildSegments(facts, ScorePieces, pieces => quality.Evaluate(pieces, () =>
        {
            qualityTime.Start();
            try
            {
                (PlanKey? key, int layouts) = EvaluateSegmentQuality(context, requests, facts, pieces);
                qualityLayouts += layouts;
                if (layouts > 0 && qualityLayouts % 10 == 0)
                {
                    string currentQuality = key is PlanKey measured ? DimensionPlan.DescribePlanKey(measured) : "unknown";
                    CommonUtils.Logging.LogManager.ResolveLogger().Write(DateTime.Now, Microsoft.Extensions.Logging.LogLevel.Information, nameof(DimensionPlacement),
                        $"Segments quality: layouts {qualityLayouts}, reused {quality.Reused}, elapsed {qualityTime.Elapsed.TotalMilliseconds:0.##} ms; current {currentQuality}.", null);
                }
                return key;
            }
            finally
            {
                qualityTime.Stop();
            }
        }), line => DimLineJournal.LogStageMessage(DimLineJournal.Dimensions, line), IsShortenedBelowMinimum);

        for (int chain = 0; chain < facts.Length; chain++)
        {
            if (!plan.Pieces.Any(piece => piece.Chain == chain))
            {
                DimLineJournal.LogStageMessage(DimLineJournal.Dimensions, "#" + facts[chain].TraceId + " no pieces left: witnesses " + facts[chain].Witnesses.Count);
            }
        }

        var rooms = new List<DimLine>();
        var perimeter = new List<DimLine>();
        var hostWeights = new Dictionary<long, BoundaryWeight>();
        var kept = new List<ReferenceLedger.LedgerPiece>();
        int droppedShort = 0;
        int droppedAuxiliary = 0;
        foreach (ReferenceLedger.LedgerPiece piece in plan.Pieces)
        {
            if (IsShortenedBelowMinimum(piece))
            {
                droppedShort++;
                DimLineJournal.LogStageMessage(DimLineJournal.Dimensions, "#" + requests[piece.Chain].Source.TraceId + " dropped: shortened line below minimum length");
            }
            else if (HasOnlyAuxiliaryFaces(FacesOf(piece), context.Scoring.View, hostWeights))
            {
                droppedAuxiliary++;
                DimLineJournal.LogStageMessage(DimLineJournal.Dimensions, "#" + requests[piece.Chain].Source.TraceId + " dropped: only Auxiliary faces left (" + piece.References.Length + " refs)");
            }
            else
            {
                kept.Add(piece);
            }
        }

        foreach (ReferenceLedger.LedgerPiece piece in kept)
        {
            if (piece.Source is not DimLine source)
            {
                throw new InvalidOperationException($"Не удалось пересчитать оставшиеся грани цепочки #{requests[piece.Chain].Source.TraceId}.");
            }

            int parent = requests[piece.Chain].Source.TraceId;
            if (kept.Count(other => other.Chain == piece.Chain) > 1)
            {
                source = source with { TraceId = context.Scoring.TraceIds.Allocate(parent) };
            }

            source = source with { ReferenceKeys = [.. FacesOf(piece).Select(static face => face.StableKey)], ReferenceMiss = requests[piece.Chain].References.Miss };
            (source.IsPerimeter ? perimeter : rooms).Add(source);
        }

        // Audit stays on plan.Pieces: deliberate drops must not roll the view back.
        (ChainFact[] retained, PlanVerification.Measurements audit) = plan.Audit(facts);
        int requiredBefore = PlanCoverage.CollectMeasuredPairs(facts).Count;
        int requiredAfter = PlanCoverage.CollectMeasuredPairs(retained).Count;
        string message = $"Segments: removed faces {plan.RemovedFaces}, pieces {plan.Pieces.Length}, dropped Auxiliary-only {droppedAuxiliary}, dropped short {droppedShort}, unresolved {plan.Issues.Length}; before13 required {requiredBefore}, retained {requiredAfter}, exact changed {audit.ExactLost.Length}, lost {audit.Lost.Length}; full {measurements.Full}, reused {measurements.Reused}, crowding recalculated {crowding}; quality proposals {plan.QualityEvaluations}, full {qualityLayouts}, reused {quality.Reused}, time {qualityTime.Elapsed.TotalMilliseconds:0.##} ms.";
        DimLineJournal.LogStageMessage(DimLineJournal.Dimensions, message);
        if (plan.Issues.Length > 0)
        {
            string details = string.Join(Environment.NewLine, plan.Issues.Select(issue => $"#{requests[issue.Chain].Source.TraceId}/#{requests[issue.Other].Source.TraceId}: {issue.Reason}"));
            CommonUtils.Logging.LogManager.ResolveLogger().Write(DateTime.Now, Microsoft.Extensions.Logging.LogLevel.Warning, nameof(DimensionPlacement), message + Environment.NewLine + details, null);
        }

        if (audit.MustRollback)
        {
            string details = string.Join(Environment.NewLine, audit.Lost.Select(measure => PlanCoverage.DescribeLostMeasure(measure, facts, retained)));
            CommonUtils.Logging.LogManager.ResolveLogger().Write(DateTime.Now, Microsoft.Extensions.Logging.LogLevel.Error, nameof(DimensionPlacement), "Segments: required measurements lost before placement:" + Environment.NewLine + details, null);
            throw new InvalidOperationException($"Удаление дублей граней потеряло измерение {audit.Lost[0]}. Изменения вида отменены.");
        }

        return (rooms, perimeter);

        IEnumerable<PlanLineDimensioner.PickedFace> FacesOf(ReferenceLedger.LedgerPiece piece)
            => piece.References.Select(index => requests[piece.Chain].References.Faces[index]);

        bool IsShortenedBelowMinimum(ReferenceLedger.LedgerPiece piece)
            => piece.Source is DimLine source && ReferenceLedger.IsShortenedBelowMinimum(requests[piece.Chain].Source.Length, source.Length);

        DimLine?[] ScorePieces(IReadOnlyList<ReferenceLedger.LedgerPiece> pieces)
        {
            var sources = new DimLine?[pieces.Count];
            for (int i = 0; i < pieces.Count; i++)
            {
                ReferenceLedger.LedgerPiece piece = pieces[i];
                sources[i] = measurements.GetOrMeasure(piece.Chain, piece.References, () =>
                {
                    return PrepareRetainedSource(requests[piece.Chain], facts[piece.Chain], piece.References) is DimLine source
                        ? CompleteRetainedSource(context, source, [.. FacesOf(piece)])
                        : null;
                });
            }

            DimLine[] neighbours = sources.OfType<DimLine>().ToArray();
            for (int i = 0; i < pieces.Count; i++)
            {
                if (sources[i] is not DimLine completed)
                {
                    continue;
                }

                ReferenceLedger.LedgerPiece piece = pieces[i];
                sources[i] = measurements.CompleteCrowding(piece.Chain, piece.References, completed, neighbours, context.Scoring.GapObstacles);
                crowding++;
            }

            return sources;
        }
    }

    // Grid faces are ignored; a line with no non-Grid face is not "Auxiliary-only" and stays.
    private static bool HasOnlyAuxiliaryFaces(IEnumerable<PlanLineDimensioner.PickedFace> faces, View view, Dictionary<long, BoundaryWeight> hostWeights)
    {
        bool any = false;
        foreach (PlanLineDimensioner.PickedFace face in faces.Where(static face => face.Host != WitnessHost.Grid))
        {
            BoundaryWeight weight = BoundaryWeightResolver.ResolveCached(face.HostId, view, hostWeights);

            if (weight != BoundaryWeight.Auxiliary)
            {
                return false;
            }

            any = true;
        }

        return any;
    }

    internal static int RemoveShortAuxiliaryReferences(DimensionRunContext context, List<DimLine> perimeterLines, List<DimLine> roomLines)
    {
        int totalRemoved = 0;
        ProcessLines(perimeterLines);
        ProcessLines(roomLines);
        return totalRemoved;

        void ProcessLines(List<DimLine> lines)
        {
            for (int index = 0; index < lines.Count; index++)
            {
                DimLine line = lines[index];
                PreparedDimensionReferences prepared = context.ReferencesOf(line);
                if (prepared.Faces.Count <= 2
                    || !prepared.Faces.Any(static face => face.Weight == BoundaryWeight.Auxiliary)
                    || context.Run.CreateLine(line) is not Line geometry)
                {
                    continue;
                }

                DimensionType dimType = context.Run.GetDimensionType(geometry.Direction);
                LabelMetrics glyph = context.TextLayout.Metrics.GetForType(dimType);
                XYZ alongXyz = VectorHelper.CanonicalPlanAxis(new XYZ(geometry.Direction.X, geometry.Direction.Y, 0));
                XYZ normalXyz = XYZ.BasisZ.CrossProduct(alongXyz);
                var alongPoint = new LabelPoint(alongXyz.X, alongXyz.Y);
                var normalPoint = new LabelPoint(normalXyz.X, normalXyz.Y);

                var witnesses = new WitnessFact[prepared.Faces.Count];
                for (int i = 0; i < prepared.Faces.Count; i++)
                {
                    PlanLineDimensioner.PickedFace face = prepared.Faces[i];
                    witnesses[i] = DimLineMeasurement.CreateWitnessFact(face.Corners, alongXyz, normalXyz, face.HostId, face.Host) with { Weight = face.Weight };
                }

                int[] keptIndices = PlanGridRemoval.FilterShortAuxiliaryIndices(
                    witnesses,
                    lengthFt =>
                    {
                        int chars = Math.Max(1, ((long)Math.Round(UnitManager.FootToMm(lengthFt))).ToString(CultureInfo.InvariantCulture).Length);
                        return glyph.WithVisibleTextWidth(new VisibleText(chars, Overridden: false)).Width;
                    },
                    alongPoint,
                    normalPoint,
                    (removed, reason) =>
                    {
                        totalRemoved++;
                        DimLineJournal.LogStageMessage(DimLineJournal.Dimensions, $"#{line.TraceId} {removed.Host} {removed.HostId} removed: {reason}");
                    });

                if (keptIndices.Length != prepared.Faces.Count)
                {
                    lines[index] = PlanGridRemoval.TrimToKeptWitnesses(line, alongXyz, witnesses, keptIndices) with
                    {
                        ReferenceKeys = [.. keptIndices.Select(i => prepared.Faces[i].StableKey)],
                    };
                }
            }
        }
    }

    internal static void RefreshPlacementScores(DimensionRunContext context, List<DimLine> perimeterLines, List<DimLine> roomLines)
    {
        List<DimLine> lines = [.. perimeterLines, .. roomLines];
        for (int i = 0; i < lines.Count; i++)
        {
            DimLine line = lines[i];
            lines[i] = CompleteRetainedSource(context, line, context.FacesOf(line));
        }

        lines = DimLineCrowding.RecalculateCrowdingAndCrossings(lines, context.Scoring.GapObstacles);
        for (int i = 0; i < perimeterLines.Count; i++)
        {
            perimeterLines[i] = lines[i];
        }
        for (int i = 0; i < roomLines.Count; i++)
        {
            roomLines[i] = lines[perimeterLines.Count + i];
        }
    }

    private static (PlanKey? Key, int Layouts) EvaluateSegmentQuality(DimensionRunContext context, IReadOnlyList<DimensionPlacementRequest> original, ChainFact[] facts, IReadOnlyList<ReferenceLedger.LedgerPiece> pieces)
    {
        var requests = new List<DimensionPlacementRequest>(pieces.Count);
        try
        {
            for (int i = 0; i < pieces.Count; i++)
            {
                ReferenceLedger.LedgerPiece piece = pieces[i];
                if (PrepareRetainedSource(original[piece.Chain], facts[piece.Chain], piece.References) is not DimLine source
                    || context.Run.CreateLine(source) is not Line geometry)
                {
                    return (null, 0);
                }

                List<PlanLineDimensioner.PickedFace> faces = [.. piece.References.Select(index => original[piece.Chain].References.Faces[index])];
                PreparedDimensionReferences retained = original[piece.Chain].References with { Faces = faces };
                requests.Add(new(geometry, context.Run.GetDimensionType(source.Direction), new(source.Direction, source.ShiftNormal), source, retained));
            }

            ChainFact[] trial = [.. requests.Select((request, i) => CreateChainFact(context, request, i))];
            for (int i = 0; i < requests.Count; i++)
            {
                // Assign unique diagnostic keys only after the audit has used the real source identities.
                requests[i] = requests[i] with { Source = requests[i].Source with { TraceId = i + 1 } };
                trial[i] = trial[i] with { TraceId = i + 1 };
            }
            return DimensionPlan.EvaluateFixedRequests(context, requests, trial);
        }
        finally
        {
            foreach (DimensionPlacementRequest request in requests)
            {
                request.Line.Dispose();
            }
        }
    }

    private static DimLine? PrepareRetainedSource(DimensionPlacementRequest request, ChainFact fact, int[] references)
    {
        bool[] keep = [.. Enumerable.Range(0, fact.Witnesses.Count).Select(references.Contains)];
        if (TrimToRetainedReferences(request.Source, fact, keep) is not DimLine source)
        {
            return null;
        }

        PlanLineDimensioner.PickedFace[] faces = [.. references.Select(index => request.References.Faces[index])];
        HashSet<long> hosts = [.. faces.SelectMany(static face => new[] { face.HostId, ElementIdHelper.GetRaw(face.Reference.ElementId) })];
        HashSet<string> keys = [.. faces.Select(static face => face.StableKey)];
        double[] alongFt = [.. faces.Select(face => VectorHelper.CalculateCentroid(face.Corners).DotProduct(source.Direction))];
        FaceDuplicates.Owner[] owners = [.. faces.Select(static face => new FaceDuplicates.Owner(face.HostId, face.Weight))];
        Array.Sort(alongFt, owners);
        return source.KeepBoundaryIds(hosts.Contains) with
        {
            DimensionElementIds = [.. source.DimensionElementIds.Where(hosts.Contains)],
            CrossingFaceReferences = [.. source.CrossingFaceReferences.Where(keys.Contains)],
            CornerFaceReferences = [.. source.CornerFaceReferences.Where(keys.Contains)],
            ReferenceAlongFt = alongFt,
            ReferenceOwners = owners,
            ReferenceFaces = [],
            DuplicateFaces = 0,
            DuplicateWith = [],
        };
    }

    private static DimLine ScoreRetainedSource(DimensionRunContext context, DimLine source, IReadOnlyList<PlanLineDimensioner.PickedFace> faces, IReadOnlyList<DimLine> neighbours)
    {
        DimLine completed = CompleteRetainedSource(context, source, faces);
        return DimLineCrowding.RecalculateCrowdingAndCrossings(completed, neighbours, context.Scoring.GapObstacles);
    }

    internal static DimLine CompleteRetainedSource(DimensionRunContext context, DimLine source, IReadOnlyList<PlanLineDimensioner.PickedFace> faces)
    {
        DimLine axis = context.Scoring.WithWallAxisGap(source);
        DimLine measured = context.Scoring.References.MeasureAndScoreLine(axis, faces);
        return context.Scoring.CompleteMeasuredScore(measured);
    }

    internal static (List<DimLine> Rooms, List<DimLine> Perimeter) MergeFinalCollinear(DimensionRunContext context, List<DimLine> roomLines, List<DimLine> perimeterLines, ChainFact[] required, IReadOnlyList<PlanWallAxes.Axis> clearance)
    {
        List<DimLine> lines = [.. perimeterLines, .. roomLines];
        int accepted = 0;
        var rejected = new SortedDictionary<string, int>(StringComparer.Ordinal);
        bool changed;
        do
        {
            changed = false;
            for (int i = 0; i < lines.Count && !changed; i++)
            {
                for (int j = i + 1; j < lines.Count && !changed; j++)
                {
                    MergeFrame frame = MergeFrame.Create(lines[i], lines[j]);
                    if (!frame.HaveSameShiftWithinGap(RoomMergePair.CollinearSameLineMm) || !frame.AreAlongRangesConnected(UnitManager.MmToFoot(300)))
                    {
                        continue;
                    }

                    var options = new List<(DimLine Source, PreparedDimensionReferences References)>();
                    List<PlanLineDimensioner.PickedFace> faces = [.. context.FacesOf(lines[i]).Concat(context.FacesOf(lines[j]))
                        .GroupBy(static face => face.StableKey, StringComparer.Ordinal).Select(static group => group.First())];
                    Dictionary<long, string> miss = lines[i].ReferenceMiss.Concat(lines[j].ReferenceMiss)
                        .GroupBy(static item => item.Key).ToDictionary(static group => group.Key, static group => group.First().Value);
                    var references = new PreparedDimensionReferences(faces, miss);
                    ChainFact[] parents = [CreateFact(lines[i]), CreateFact(lines[j])];
                    DimLine[]? neighbours = null;
                    foreach (double offset in RoomMergePair.EnumeratePlanAxisOffsets(frame))
                    {
                        if (RoomLineMerger.BuildFinalCollinearLine(lines[i], lines[j], frame.CreateSpanAtOffset(offset), context.Scoring.GapWalls) is not DimLine joined)
                        {
                            break;
                        }

                        neighbours ??= [.. lines.Where((_, k) => k != i && k != j)];
                        if (!PlanWallAxes.HasMovementClearance(lines[i], joined, clearance, neighbours)
                            || !PlanWallAxes.HasMovementClearance(lines[j], joined, clearance, neighbours))
                        {
                            Reject("clearance below 1000 mm");
                            continue;
                        }

                        if (!PlanAxisPositions.StaysWithinOriginalAxisCap(joined, required, context.Scoring.TraceIds, [lines[i].TraceId, lines[j].TraceId], id => context.FineMovedAxes.TryGetValue(id, out double fine) ? fine : 0))
                        {
                            Reject("shift outside forward 250 mm steps");
                            continue;
                        }

                        using Line? geometry = context.Run.CreateLine(joined);
                        if (geometry is null)
                        {
                            Reject("short geometry");
                            continue;
                        }

                        var request = new DimensionPlacementRequest(geometry, context.Run.GetDimensionType(joined.Direction), new(joined.Direction, joined.ShiftNormal), joined, references);
                        ChainFact fact = CreateChainFact(context, request, 0);
                        if (DimensionAnalysis.HasNearWitnesses(fact, DimensionThresholds.FacePickMm))
                        {
                            Reject("faces closer than FacePickMm");
                            continue;
                        }

                        if (!RoomLineMerger.PreservesFinalMeasurements(parents, fact))
                        {
                            Reject("required aggregate or segment would disappear");
                            continue;
                        }

                        DimLine scored = ScoreRetainedSource(context, joined, faces, neighbours);
                        options.Add((scored, references));
                    }

                    if (options.Count == 0)
                    {
                        continue;
                    }

                    double best = options.Max(static option => option.Source.Score!.Value.Total);
                    var tied = options.Where(option => option.Source.Score!.Value.Total == best || best - option.Source.Score!.Value.Total < DimensionThresholds.DimLineScoreTieShare).ToList();
                    if (tied.Count != 1)
                    {
                        Reject("ambiguous axis");
                        continue;
                    }

                    DimLine source = tied[0].Source with
                    {
                        TraceId = context.Scoring.TraceIds.Allocate(lines[i].TraceId, lines[j].TraceId),
                        ReferenceKeys = [.. tied[0].References.Faces.Select(static face => face.StableKey)],
                        ReferenceMiss = tied[0].References.Miss,
                    };
                    DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"#{lines[i].TraceId}+#{lines[j].TraceId}->#{source.TraceId} final collinear");
                    lines.RemoveAt(j);
                    lines.RemoveAt(i);
                    lines.Add(source);
                    accepted++;
                    changed = true;
                }
            }
        } while (changed);

        DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"Final collinear: accepted {accepted}; skipped {string.Join(", ", rejected.Select(static pair => pair.Key + " " + pair.Value))}");
        return ([.. lines.Where(static line => !line.IsPerimeter)], [.. lines.Where(static line => line.IsPerimeter)]);

        void Reject(string reason) => rejected[reason] = rejected.TryGetValue(reason, out int count) ? count + 1 : 1;

        ChainFact CreateFact(DimLine source)
        {
            using Line geometry = context.Run.CreateLine(source)!;
            var request = new DimensionPlacementRequest(geometry, context.Run.GetDimensionType(source.Direction), new(source.Direction, source.ShiftNormal), source, context.ReferencesOf(source));
            return CreateChainFact(context, request, 0);
        }
    }

    internal static (List<DimensionPlacementRequest> Requests, ChainFact[] Facts) PrepareRequestsAndFacts(DimensionRunContext context, IReadOnlyList<DimLine> perimeterLines, IReadOnlyList<DimLine> roomLines)
    {
        List<DimensionPlacementRequest> requests = BuildRequests(context, perimeterLines, roomLines);
        return (requests, [.. requests.Select((request, index) => CreateChainFact(context, request, index))]);
    }

    private static List<DimensionPlacementRequest> BuildRequests(DimensionRunContext context, IReadOnlyList<DimLine> perimeterLines, IReadOnlyList<DimLine> roomLines)
    {
        var requests = new List<DimensionPlacementRequest>(perimeterLines.Count + roomLines.Count);

        foreach (DimLine line in perimeterLines.Concat(roomLines))
        {
            if (context.Run.CreateLine(line) is not Line geometry)
            {
                DimLineJournal.LogStageMessage(DimLineJournal.Dimensions, "#" + line.TraceId + " no request: line too short");
                continue;
            }

            PreparedDimensionReferences selected = context.ReferencesOf(line);
            XYZ direction = geometry.Direction;
            requests.Add(new DimensionPlacementRequest(
                geometry,
                context.Run.GetDimensionType(direction),
                new TextLayoutChainAxes(direction, line.ShiftNormal),
                line,
                selected));
        }

        return requests;
    }

    internal static DimensionPlacementRequest? PrepareGridRemovalRequest(DimensionRunContext context, DimensionPlacementRequest original, ChainFact fact, int[] references, IReadOnlyList<DimLine> neighbours)
    {
        if (PrepareRetainedSource(original, fact, references) is not DimLine source)
        {
            return null;
        }
        PlanLineDimensioner.PickedFace[] faces = [.. references.Select(i => original.References.Faces[i])];
        source = ScoreRetainedSource(context, source, faces, neighbours);
        if (context.Run.CreateLine(source) is not Line geometry)
        {
            return null;
        }
        return original with { Line = geometry, Source = source, References = original.References with { Faces = [.. faces] } };
    }

    internal static ChainFact CreateChainFact(DimensionRunContext context, DimensionPlacementRequest request, int index)
    {
        DimensionTextLayoutSession textLayout = context.TextLayout;
        XYZ direction = request.Line.Direction;
        XYZ along = VectorHelper.CanonicalPlanAxis(new XYZ(direction.X, direction.Y, 0));
        XYZ normal = XYZ.BasisZ.CrossProduct(along);
        List<WitnessFact> witnesses = [.. request.References.Faces.Select(face =>
        {
            WitnessFact fact = DimLineMeasurement.CreateWitnessFact(face.Corners, along, normal, face.HostId, face.Host);
            string key = face.StableKey;
            return fact with
            {
                ReferenceKey = key,
                CrossesLine = request.Source.CrossingFaceReferences.Contains(key),
                IsCorner = request.Source.CornerFaceReferences.Contains(key),
                Weight = face.Weight,
            };
        })];
        LabelMetrics typeMetrics = textLayout.Metrics.GetForType(request.Type);
        List<LabelFact> labels = ReferenceLedger.BuildSegmentLabels(
            witnesses,
            chars => UnitManager.FootToMm(typeMetrics.WithVisibleTextWidth(new VisibleText(chars, Overridden: false)).Width),
            UnitManager.FootToMm(typeMetrics.Height));
        return new ChainFact(
            index,
            request.Source.IsPerimeter,
            along.X,
            along.Y,
            UnitManager.FootToMm(request.Line.Origin.DotProduct(normal), 9),
            witnesses,
            labels,
            request.Source.WallAxisGapMm,
            Room: string.Empty,
            RoomAreaM2: 0)
        {
            TraceId = request.Source.TraceId,
            Weight = request.Source.Weight,
            RoomCount = request.Source.Rooms.Count,
            ReferenceElementIds = [.. request.References.Faces.Select(static face => face.HostId).Distinct()],
            RoomIds = ReferenceLedger.CollectRoomIds(request.Source),
            Score = request.Source.Score,
            ShiftNormal = new LabelPoint(request.Source.ShiftNormal.X, request.Source.ShiftNormal.Y),
        };
    }

    private static DimLine? TrimToRetainedReferences(DimLine source, ChainFact fact, bool[] keep)
    {
        bool reversed = source.Direction.X * fact.Dx + source.Direction.Y * fact.Dy < 0;
        double min = UnitManager.FootToMm(reversed ? -source.AlongMax : source.AlongMin);
        double max = UnitManager.FootToMm(reversed ? -source.AlongMin : source.AlongMax);
        if (ReferenceLedger.FindRetainedExtent(fact, keep, min, max) is not { } span)
        {
            return null;
        }

        double newMin = reversed ? -span.MaxMm : span.MinMm;
        double newMax = reversed ? -span.MinMm : span.MaxMm;
        double oldMin = reversed ? -max : min;
        double oldMax = reversed ? -min : max;
        double start = newMin == oldMin ? source.AlongMin : UnitManager.MmToFoot(newMin);
        double end = newMax == oldMax ? source.AlongMax : UnitManager.MmToFoot(newMax);
        return source with { AlongMin = start, AlongMax = end };
    }

    private readonly record struct GridStatistics(HashSet<ElementId> Accepted, SortedDictionary<long, (int Requested, int Accepted)> Grids);

    private static void UpdateGridStatistics(IReadOnlyList<PlanLineDimensioner.PickedFace> faces, bool[] keep, GridStatistics stats)
    {
        for (int k = 0; k < keep.Length; k++)
        {
            if (keep[k] && faces[k].Host == WitnessHost.Grid)
            {
                long grid = faces[k].HostId;
                (int requested, int taken) = stats.Grids.TryGetValue(grid, out var count) ? count : (0, 0);
                stats.Grids[grid] = (requested + 1, taken + (stats.Accepted.Contains(faces[k].Reference.ElementId) ? 1 : 0));
            }
        }
    }

    private static string FormatWitnesses(ChainFact fact, Func<int, bool> pick, Func<int, string>? suffix = null) =>
        string.Join(", ", Enumerable.Range(0, fact.Witnesses.Count).Where(pick)
            .Select(k => fact.Witnesses[k].HostId + "@" + Math.Round(fact.Witnesses[k].AlongMm).ToString(CultureInfo.InvariantCulture) + (suffix?.Invoke(k) ?? string.Empty)));

    private static string DescribeMissingReferences(PreparedDimensionReferences prepared, bool[] keep)
    {
        var parts = new SortedDictionary<long, string>(prepared.Miss);
        var keptHosts = new HashSet<long>();
        for (int index = 0; index < prepared.Faces.Count; index++)
        {
            long hostId = prepared.Faces[index].HostId;
            if (hostId == 0)
            {
                continue;
            }

            if (keep[index])
            {
                _ = keptHosts.Add(hostId);
                _ = parts.Remove(hostId);
            }
            else if (!keptHosts.Contains(hostId) && !parts.ContainsKey(hostId))
            {
                parts[hostId] = "ledger";
            }
        }

        return parts.Count == 0
            ? string.Empty
            : " miss " + string.Join(" ", parts.Select(static pair => pair.Key + "=" + pair.Value));
    }

    private static bool[] GetAcceptedReferences(Document doc, List<PlanLineDimensioner.PickedFace> faces, bool[] keep, Dimension dimension, HashSet<ElementId> accepted)
    {
        HashSet<string> references = [.. dimension.References.Cast<Reference>().Select(reference => reference.ConvertToStableRepresentation(doc))];
        return [.. faces.Select((face, k) => keep[k] && (references.Contains(face.StableKey) || (face.Host == WitnessHost.Grid && accepted.Contains(face.Reference.ElementId))))];
    }

    private static Line WithOverhang(Line line, bool extendStart, bool extendEnd)
    {
        double overhangFt = UnitManager.MmToFoot(DimensionThresholds.DimensionLineOverhangMm);
        XYZ startPoint = line.GetEndPoint(0);
        XYZ endPoint = line.GetEndPoint(1);
        XYZ overhangStart = extendStart ? startPoint - line.Direction * overhangFt : startPoint;
        XYZ overhangEnd = extendEnd ? endPoint + line.Direction * overhangFt : endPoint;
        return Line.CreateBound(overhangStart, overhangEnd);
    }
}
