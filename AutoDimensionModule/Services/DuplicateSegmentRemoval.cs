using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
using RevitUtils.Helpers;
using System.Globalization;

namespace AutoDimensionModule.Services;

internal static class DuplicateSegmentRemoval
{
    internal static RunLines RemoveDuplicateSegments(DimensionRunContext context, RunLines lines)
    {
        (List<DimensionPlacementRequest> requests, ChainFact[] facts) = DimensionChainRequests.PrepareRequestsAndFacts(context, lines);
        var measurements = new RetainedLineScoreCache();
        var quality = new RetainedPlanQualityCache();
        var qualityTime = new System.Diagnostics.Stopwatch();
        int qualityLayouts = 0;
        int crowding = 0;
        var hostWeights = new Dictionary<long, BoundaryWeight>();
        // Later rounds re-evaluate the same faces and re-emit the same connector verdicts: one row per distinct line.
        var ledgerRows = new HashSet<string>(StringComparer.Ordinal);
        ReferenceLedger.SegmentRemoval removal = ReferenceLedger.RemoveDuplicateSegments(
            facts,
            [.. requests.Select(static request => request.Source.Length)],
            ScorePieces,
            pieces => quality.Evaluate(pieces, () =>
            {
                qualityTime.Start();
                try
                {
                    (PlanKey? key, int layouts) = EvaluateSegmentQuality(context, requests, facts, pieces);
                    qualityLayouts += layouts;
                    if (layouts > 0 && qualityLayouts % 10 == 0)
                    {
                        string currentQuality = key is PlanKey measured ? DimensionPlan.DescribePlanKey(measured) : "unknown";
                        CommonUtils.Logging.LogManager.ResolveLogger().Write(DateTime.Now, Microsoft.Extensions.Logging.LogLevel.Information, nameof(DuplicateSegmentRemoval),
                            $"Segments quality: layouts {qualityLayouts}, reused {quality.Reused}, elapsed {qualityTime.Elapsed.TotalMilliseconds:0.##} ms; current {currentQuality}.", null);
                    }
                    return key;
                }
                finally
                {
                    qualityTime.Stop();
                }
            }),
            piece => HasOnlyAuxiliaryFaces(FacesOf(piece), context.Scoring.View, hostWeights),
            line => {
                if (ledgerRows.Add(line))
                {
                    DimLineJournal.LogStageMessage(DimLineJournal.Dimensions, line);
                }
            });
        ReferenceLedger.SegmentPlan plan = removal.Plan;
        PlanVerification.Measurements audit = removal.Audit;
        ChainFact[] retained = removal.Retained;

        // Faces stage 13 removed from a chain stay known to stage 14 pairing: chain keys before 13 minus keys kept on the chain's surviving pieces.
        var keptByChain = new Dictionary<int, HashSet<string>>();
        foreach (ReferenceLedger.KeptPiece kept in removal.Kept)
        {
            if (!keptByChain.TryGetValue(kept.Piece.Chain, out HashSet<string>? chainKeys))
            {
                keptByChain[kept.Piece.Chain] = chainKeys = [];
            }

            chainKeys.UnionWith(FacesOf(kept.Piece).Select(static face => face.StableKey));
        }

        var rooms = new List<DimLine>();
        var perimeter = new List<DimLine>();
        foreach (ReferenceLedger.KeptPiece kept in removal.Kept)
        {
            HashSet<string> retainedKeys = keptByChain[kept.Piece.Chain];
            DimLine source = kept.Source with
            {
                ReferenceKeys = [.. FacesOf(kept.Piece).Select(static face => face.StableKey)],
                RemovedReferenceKeys = [.. requests[kept.Piece.Chain].Source.ReferenceKeys.Where(key => !retainedKeys.Contains(key))],
                ReferenceMiss = requests[kept.Piece.Chain].References.Miss,
            };
            (source.IsPerimeter ? perimeter : rooms).Add(source);
        }

        string message = $"Segments: removed faces {plan.RemovedFaces}, pieces {plan.Pieces.Length}, dropped Auxiliary-only {removal.DroppedAuxiliary}, dropped short {removal.DroppedShort}, unresolved {plan.Issues.Length}; before13 required {removal.RequiredBefore}, retained {removal.RequiredAfter}, exact changed {audit.ExactLost.Length}, lost {audit.Lost.Length}; full {measurements.Full}, reused {measurements.Reused}, crowding recalculated {crowding}; quality proposals {plan.QualityEvaluations}, full {qualityLayouts}, reused {quality.Reused}, time {qualityTime.Elapsed.TotalMilliseconds:0.##} ms.";
        DimLineJournal.LogStageMessage(DimLineJournal.Dimensions, message);
        if (plan.Issues.Length > 0)
        {
            string details = string.Join(Environment.NewLine, plan.Issues.Select(issue => $"#{requests[issue.Chain].Source.TraceId}/#{requests[issue.Other].Source.TraceId}: {issue.Reason}"));
            CommonUtils.Logging.LogManager.ResolveLogger().Write(DateTime.Now, Microsoft.Extensions.Logging.LogLevel.Warning, nameof(DuplicateSegmentRemoval), message + Environment.NewLine + details, null);
        }

        if (audit.MustRollback)
        {
            string details = string.Join(Environment.NewLine, audit.Lost.Select(measure => PlanCoverage.DescribeLostMeasure(measure, facts, retained)));
            CommonUtils.Logging.LogManager.ResolveLogger().Write(DateTime.Now, Microsoft.Extensions.Logging.LogLevel.Error, nameof(DuplicateSegmentRemoval), "Segments: required measurements lost before placement:" + Environment.NewLine + details, null);
            throw new InvalidOperationException($"Удаление дублей граней потеряло измерение {audit.Lost[0]}. Изменения вида отменены.");
        }

        return new RunLines(rooms, perimeter);

        IEnumerable<PlanLineDimensioner.PickedFace> FacesOf(ReferenceLedger.LedgerPiece piece)
            => piece.References.Select(index => requests[piece.Chain].References.Faces[index]);

        DimLine?[] ScorePieces(IReadOnlyList<ReferenceLedger.LedgerPiece> pieces)
        {
            var sources = new DimLine?[pieces.Count];
            for (int i = 0; i < pieces.Count; i++)
            {
                ReferenceLedger.LedgerPiece piece = pieces[i];
                sources[i] = measurements.GetOrMeasure(piece.Chain, piece.References, () =>
                {
                    return DimensionChainRequests.PrepareRetainedSource(requests[piece.Chain], facts[piece.Chain], piece.References) is DimLine source
                        ? DimensionChainRequests.CompleteRetainedSource(context, source, [.. FacesOf(piece)])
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

    internal static int RemoveShortAuxiliaryReferences(DimensionRunContext context, RunLines runLines)
    {
        int totalRemoved = 0;
        // Faces of one line share the row: "#id Grid 1, Grid 2 removed: <reason>" instead of a row per face.
        var removedByLine = new Dictionary<(int TraceId, string Reason), List<string>>();
        ProcessLines(runLines.Perimeter);
        ProcessLines(runLines.Rooms);
        foreach (KeyValuePair<(int TraceId, string Reason), List<string>> removed in removedByLine)
        {
            DimLineJournal.LogStageMessage(DimLineJournal.Dimensions, $"#{removed.Key.TraceId} {string.Join(", ", removed.Value)} removed: {removed.Key.Reason}");
        }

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
                        var key = (line.TraceId, reason);
                        if (!removedByLine.TryGetValue(key, out List<string>? faces))
                        {
                            removedByLine[key] = faces = [];
                        }

                        faces.Add($"{removed.Host} {removed.HostId}");
                    });

                if (keptIndices.Length != prepared.Faces.Count)
                {
                    HashSet<int> keptSet = [.. keptIndices];
                    lines[index] = PlanGridRemoval.TrimToKeptWitnesses(line, alongXyz, witnesses, keptIndices) with
                    {
                        ReferenceKeys = [.. keptIndices.Select(i => prepared.Faces[i].StableKey)],
                        RemovedReferenceKeys = [.. line.RemovedReferenceKeys
                            .Concat(prepared.Faces.Where((_, i) => !keptSet.Contains(i)).Select(static face => face.StableKey))],
                    };
                }
            }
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
                if (DimensionChainRequests.PrepareRetainedSource(original[piece.Chain], facts[piece.Chain], piece.References) is not DimLine source
                    || context.Run.CreateLine(source) is not Line geometry)
                {
                    return (null, 0);
                }

                List<PlanLineDimensioner.PickedFace> faces = [.. piece.References.Select(index => original[piece.Chain].References.Faces[index])];
                PreparedDimensionReferences retained = original[piece.Chain].References with { Faces = faces };
                requests.Add(new(geometry, context.Run.GetDimensionType(source.Direction), new(source.Direction, source.ShiftNormal), source, retained));
            }

            ChainFact[] trial = [.. requests.Select((request, i) => DimensionChainRequests.CreateChainFact(context, request, i))];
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
}
