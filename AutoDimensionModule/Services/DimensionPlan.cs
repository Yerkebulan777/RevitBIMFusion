using System.Globalization;
using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class DimensionPlan
{
    private const double ObstacleCellFt = 5;

    private sealed record Chain(DimLine Line, PlanEvaluation.Chain Prepared, IReadOnlyList<PlanWallAxes.Axis> Obstacles, IReadOnlyList<DimLine> DimensionLines);
    private sealed record PlanContext(Document Document, DimensionRunContext Context, List<DimLine> PerimeterLines, List<DimLine> RoomLines);
    private readonly record struct AxisRejectionOptions(double? MinSpaceMm = null, double PriorShiftMm = 0);

    internal static (List<DimLine> Rooms, List<DimLine> Perimeter) OptimizeLinePositions(Document document, DimensionRunContext context, List<DimLine> perimeterLines, List<DimLine> roomLines, IReadOnlyList<PlanWallAxes.Axis> clearance)
    {
        (roomLines, perimeterLines, List<Chain> chains, PlanGridRemoval.Result grids, PlanEvaluation simulator, PlanKey viewBefore, int gridLayouts) =
            RemoveReferences(context, document, perimeterLines, roomLines);
        int[] all = [.. Enumerable.Range(0, chains.Count)];
        var plan = new PlanContext(document, context, perimeterLines, roomLines);
        (Dictionary<int, double> fineMoved, List<Chain> searchChains, PlanEvaluation searchSimulator, PlanKey searchBefore, int fineLayouts) =
            ShiftBlockingNeighborLines(plan, chains, simulator, viewBefore);
        gridLayouts += fineLayouts;
        PlanChain[] planChains = [.. searchChains.Select(chain => new PlanChain(chain.Line.TraceId, chain.Prepared.AxesMm, chain.Prepared.RowPitchMm)
        {
            Score = chain.Line.Score?.Total ?? 0,
            ShiftPriority = chain.Line.ShiftScore,
        })];
        int budget = DimensionThresholds.PlanMaxSimulations;
        var layoutTime = System.Diagnostics.Stopwatch.StartNew();
        // The full view is one interacting component until leader/repair reach proves smaller independent groups.
        PlanResult result = searchBefore.U == 0 && searchBefore.C == 0
            ? new PlanResult(new int[searchChains.Count], searchBefore, searchBefore, "no text problems", 0, 0)
            : PlanSearch.FindBestAxisPositions(planChains, [],
                choice => searchSimulator.EvaluatePlan(all, choice, layout: true),
                choice => searchSimulator.ScreenPlan(all, choice), budget,
                (choice, limit) => searchSimulator.EvaluatePlan(all, choice, layout: true, abortUnresolved: limit),
                (current, next) => searchSimulator.HasMoveClearance(current, next, clearance),
                choice => searchSimulator.FindFocus(all, choice),
                DimensionThresholds.PlanMaxChainProbes);
        layoutTime.Stop();
        var moved = new Dictionary<int, double>(fineMoved);
        if (result.Key.PreservesBaseline(searchBefore))
        {
            for (int i = 0; i < searchChains.Count; i++)
            {
                searchSimulator.Current[i] = result.Choice[i];
                if (result.Choice[i] != 0)
                {
                    int traceId = searchChains[i].Line.TraceId;
                    double delta = searchChains[i].Prepared.CalculateShiftMm(result.Choice[i]);
                    moved[traceId] = moved.TryGetValue(traceId, out double prior) ? prior + delta : delta;
                }
            }
        }

        List<DimLine> selectedRooms = ApplyAxisShifts(roomLines, moved, context.Scoring);
        List<DimLine> selectedPerimeter = ApplyAxisShifts(perimeterLines, moved, context.Scoring);
        DimensionChainRequests.RefreshPlacementScores(context, selectedPerimeter, selectedRooms);
        Dictionary<int, DimLine> selectedLines = selectedPerimeter.Concat(selectedRooms).ToDictionary(static line => line.TraceId);
        PlanEvaluation.Chain[] depthBaseline = [.. searchChains.Select((chain, i) => chain.Prepared with
        {
            Source = selectedLines[chain.Line.TraceId],
            Fact = chain.Prepared.GetFactAtAxis(searchSimulator.Current[i]),
        })];
        ChainFact[] original = grids.Required;
        HashSet<PlanMeasure> required = PlanCoverage.CollectMeasuredPairs(original);
        WarnNewNeighbourFaces(context, selectedPerimeter, selectedRooms, original);
        (List<DimLine> mergedRooms, List<DimLine> mergedPerimeter) = MergeFinalCollinear(context, selectedRooms, selectedPerimeter, original, clearance);
        DimensionChainRequests.RefreshPlacementScores(context, mergedPerimeter, mergedRooms);
        var final = ForecastFixed(document, context, mergedPerimeter, mergedRooms, depthBaseline);
        int finalLayouts = final.FullLayouts;
        PlanKey rawSelected = result.Choice.Any(static axis => axis != 0) ? result.Key : searchBefore;
        PlanKey selectedKey = rawSelected with { M = rawSelected.M + CalculateFineShiftRows(chains, fineMoved) };
        PlanKey key = final.Key with { H = CountRetained(final.Facts), M = final.Key.M + CalculateTotalShift(chains, [.. mergedPerimeter, .. mergedRooms], context.Scoring.TraceIds) };
        if (!key.PreservesBaseline(viewBefore) || key.CompareTo(selectedKey) < 0)
        {
            DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"Final collinear: view reject {DescribePlanKey(viewBefore)} -> {DescribePlanKey(key)}, selected axes retained");
            mergedRooms = selectedRooms;
            mergedPerimeter = selectedPerimeter;
            final = ForecastFixed(document, context, mergedPerimeter, mergedRooms, depthBaseline);
            finalLayouts += final.FullLayouts;
            key = final.Key with { H = CountRetained(final.Facts), M = final.Key.M + CalculateTotalShift(chains, [.. mergedPerimeter, .. mergedRooms], context.Scoring.TraceIds) };
        }

        foreach (KeyValuePair<int, double> move in moved)
        {
            DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"#{move.Key} plan: axis {FormatNumber(move.Value)} mm");
        }

        string message = $"Placement: chains {chains.Count}, R0 {required.Count}, component whole view (independence unproved), axes moved {moved.Count}; " +
            $"candidate states {result.Simulations} of {budget}, screens {result.Screens}, proven pruned {result.Pruned}; " +
            $"full layouts {searchSimulator.LayoutEvaluations + gridLayouts + finalLayouts}, reused {searchSimulator.LayoutCacheHits}, search {FormatNumber(layoutTime.Elapsed.TotalMilliseconds)} ms; " +
            $"whole view {DescribePlanKey(viewBefore)} -> {DescribePlanKey(key)}, labels {final.Labels}, stop {result.Stop}; key time, ms: {searchSimulator.Times}";
        LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Information, nameof(DimensionPlan), message, null);
        context.TextLayout.SetForecast(new PlanVerification.Forecast(key, final.Labels, original, final.Conflicts), final.Layout, final.Facts);
        return (mergedRooms, mergedPerimeter);

        int CountRetained(ChainFact[] actual) => required.Count(PlanCoverage.CollectMeasuredPairs(actual).Contains);
    }

    private static (List<DimLine> Rooms, List<DimLine> Perimeter, List<Chain> Chains, PlanGridRemoval.Result Removal, PlanEvaluation Evaluation, PlanKey Key, int Layouts) RemoveReferences(
        DimensionRunContext context, Document document, List<DimLine> perimeterLines, List<DimLine> roomLines)
    {
        _ = document;
        (List<DimensionPlacementRequest> requests, ChainFact[] facts) = DimensionChainRequests.PrepareRequestsAndFacts(context, perimeterLines, roomLines);
        List<Chain> chains = PrepareChains(context, requests, facts, candidates: false);
        PlanGridRemoval.Result removal = PlanGridRemoval.Run([.. chains.Select(static chain => chain.Prepared)], TextLayoutPreparation<ElementId>.Forecast, PrepareTrial,
            message => DimLineJournal.LogStageMessage(DimLineStyles.Planning, message));
        PlanEvaluation simulator = removal.Evaluation;
        PlanKey key = removal.Key;
        int layouts = removal.Layouts - simulator.LayoutEvaluations;
        if (removal.References.Where((kept, i) => kept.Length != facts[i].Witnesses.Count).Any())
        {
            DimLine[] remaining = [.. removal.Chains.Select((chain, i) => chain.Source! with
            {
                ReferenceKeys = [.. removal.References[i].Select(k => requests[i].References.Faces[k].StableKey)],
            })];
            Dictionary<int, DimLine> retained = context.Scoring.RefreshCrowding(remaining).ToDictionary(static line => line.TraceId);
            roomLines = [.. roomLines.Select(line => retained.TryGetValue(line.TraceId, out DimLine? source) ? source : line)];
            perimeterLines = [.. perimeterLines.Select(line => retained.TryGetValue(line.TraceId, out DimLine? source) ? source : line)];
            int[] all = [.. Enumerable.Range(0, chains.Count)];
            chains = PrepareChains(context, perimeterLines, roomLines, candidates: false);
            layouts = removal.Layouts;
            simulator = new PlanEvaluation([.. chains.Select(static chain => chain.Prepared)], TextLayoutPreparation<ElementId>.Forecast) { CaptureLayout = true };
            key = simulator.EvaluatePlan(all, new int[chains.Count], layout: true);
        }
        return (roomLines, perimeterLines, chains, removal, simulator, key, layouts);

        PlanEvaluation.Chain? PrepareTrial(int chain, int[] references, IReadOnlyList<PlanEvaluation.Chain> current)
        {
            DimLine[] neighbours = [.. current.Select(static item => item.Source!)];
            DimensionPlacementRequest? retained = DimensionChainRequests.PrepareGridRemovalRequest(context, requests[chain], chains[chain].Prepared.Fact, references, neighbours);
            if (retained is not { } request)
            {
                return null;
            }
            using Line geometry = request.Line;
            ChainFact fact = DimensionChainRequests.CreateChainFact(context, request, chain);
            List<Chain> prepared = PrepareChains(context, [request], [fact], candidates: false);
            return prepared[0].Prepared;
        }
    }

    private static List<Chain> PrepareChains(DimensionRunContext context, List<DimLine> perimeterLines, List<DimLine> roomLines, bool candidates)
    {
        (List<DimensionPlacementRequest> requests, ChainFact[] facts) = DimensionChainRequests.PrepareRequestsAndFacts(context, perimeterLines, roomLines);
        return PrepareChains(context, requests, facts, candidates);
    }

    private static List<Chain> PrepareChains(DimensionRunContext context, IReadOnlyList<DimensionPlacementRequest> requests, IReadOnlyList<ChainFact> facts, bool candidates)
    {
        TextLayoutPreparation<ElementId> preparation = context.TextLayout.GetPreparation(context.Scoring.View.Document);
        Dictionary<LabelObstacles, PlanXyIndex> indexes = context.ObstacleIndexes;
        DimLine[] dimensionLines = candidates ? [.. requests.Select(static request => request.Source)] : [];
        var chains = new List<Chain>();
        for (int i = 0; i < requests.Count; i++)
        {
            DimensionPlacementRequest request = requests[i];
            ChainFact fact = facts[i] with { TraceId = request.Source.TraceId };
            LabelMetrics glyph = context.TextLayout.Metrics.GetForType(request.Type);
            double rowPitchMm = UnitManager.FootToMm(LabelLayoutConfig.CalculateDefaultRowPitch(glyph.Height));
            double sign = Math.Sign(request.Source.ShiftNormal.X * -fact.Dy + request.Source.ShiftNormal.Y * fact.Dx);
            LabelObstacles obstacles = context.TextLayout.GetObstaclesForDirection(new XYZ(fact.Dx, fact.Dy, 0));
            if (!indexes.TryGetValue(obstacles, out PlanXyIndex? index))
            {
                index = PlanXyIndex.FromQuads(obstacles.Frames, ObstacleCellFt);
                indexes.Add(obstacles, index);
            }

            XYZ shift = request.Source.ShiftNormal.IsZeroLength() ? new XYZ(-fact.Dy, fact.Dx, 0) : request.Source.ShiftNormal.Normalize();
            var normal = new LabelPoint(shift.X, shift.Y);
            var data = new PlanEvaluation.Chain(fact, glyph, normal, rowPitchMm, sign == 0 ? 1 : sign, [fact.PerpMm], obstacles, index)
            {
                Source = request.Source,
                Rescore = line => DimensionChainRequests.CompleteRetainedSource(context, line, request.References.Faces),
                ShiftObstacles = context.Scoring.ShiftObstacles,
                ScoreObstacles = context.Scoring.GapObstacles,
            };
            var chain = new Chain(request.Source, data, context.Scoring.ShiftObstacles, dimensionLines);
            double priorShiftMm = context.FineMovedAxes.TryGetValue(request.Source.TraceId, out double prior) ? prior : 0;
            chains.Add(candidates ? chain with { Prepared = data with { AxesMm = BuildCandidateAxes(preparation, chain, priorShiftMm) } } : chain);
        }
        return chains;
    }

    internal static (PlanKey? Key, int Layouts) EvaluateFixedRequests(DimensionRunContext context, IReadOnlyList<DimensionPlacementRequest> requests, ChainFact[] facts)
    {
        List<Chain> chains = PrepareChains(context, requests, facts, candidates: false);
        var simulator = new PlanEvaluation(chains.Select(static chain => chain.Prepared).ToArray(), TextLayoutPreparation<ElementId>.Forecast);
        int[] all = [.. Enumerable.Range(0, chains.Count)];
        PlanKey key = simulator.EvaluatePlan(all, new int[chains.Count], layout: true);
        return (key, simulator.LayoutEvaluations);
    }

    private static (PlanKey Key, int Labels, ConflictReport Conflicts, ChainFact[] Facts, int FullLayouts, (LayoutLabel[] Labels, IReadOnlyList<LabelQuad>[] Obstacles, int[] TraceIds, LabelLayoutResult Result)? Layout) ForecastFixed(Document document, DimensionRunContext context, List<DimLine> perimeterLines, List<DimLine> roomLines, IReadOnlyList<PlanEvaluation.Chain> depthBaseline)
    {
        _ = document;
        List<Chain> chains = PrepareChains(context, perimeterLines, roomLines, candidates: false);
        int[] order = DimensionAnalysis.PlacementOrder([.. chains.Select(static chain => chain.Prepared.Fact)]);
        chains = [.. order.Select(index => chains[index])];
        var simulator = new PlanEvaluation(chains.Select(static chain => chain.Prepared).ToArray(), TextLayoutPreparation<ElementId>.Forecast, depthBaseline, context.Scoring.TraceIds) { CaptureLayout = true };
        int[] all = [.. Enumerable.Range(0, chains.Count)];
        PlanKey key = simulator.EvaluatePlan(all, new int[chains.Count], layout: true);
        return (key, simulator.LastLabels, simulator.LastConflicts, [.. chains.Select(static chain => chain.Prepared.Fact)], simulator.LayoutEvaluations, simulator.LastLayout);
    }

    private static (List<DimLine> Rooms, List<DimLine> Perimeter) MergeFinalCollinear(DimensionRunContext context, List<DimLine> roomLines, List<DimLine> perimeterLines, ChainFact[] required, IReadOnlyList<PlanWallAxes.Axis> clearance)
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
                        ChainFact fact = DimensionChainRequests.CreateChainFact(context, request, 0);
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

                        DimLine scored = DimensionChainRequests.ScoreRetainedSource(context, joined, faces, neighbours);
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
            return DimensionChainRequests.CreateChainFact(context, request, 0);
        }
    }

    private static double CalculateTotalShift(List<Chain> original, List<DimLine> final, TraceIds traceIds)
    {
        double total = 0;
        foreach (Chain before in original)
        {
            DimLine? after = final.FirstOrDefault(line => DescendsFrom(line.TraceId, before.Line.TraceId));
            if (after is not null)
            {
                double shift = UnitManager.FootToMm(after.ProjectInto(before.Line).PerpOffset - before.Line.PerpOffset);
                total += Math.Abs(shift) / before.Prepared.RowPitchMm;
            }
        }
        return total;

        bool DescendsFrom(int child, int parent) => child == parent || (traceIds.TryGetParents(child, out int[] ancestors) && ancestors.Any(ancestor => DescendsFrom(ancestor, parent)));
    }

    private static void WarnNewNeighbourFaces(DimensionRunContext context, List<DimLine> perimeterLines, List<DimLine> roomLines, ChainFact[] original)
    {
        (List<DimensionPlacementRequest> requests, ChainFact[] facts) = DimensionChainRequests.PrepareRequestsAndFacts(context, perimeterLines, roomLines);
        var before = original.ToDictionary(static fact => fact.TraceId);
        for (int i = 0; i < facts.Length; i++)
        {
            ChainFact left = facts[i] with { TraceId = requests[i].Source.TraceId };
            for (int j = i + 1; j < facts.Length; j++)
            {
                ChainFact right = facts[j] with { TraceId = requests[j].Source.TraceId };
                if (before.TryGetValue(left.TraceId, out ChainFact? oldLeft) && oldLeft is not null
                    && before.TryGetValue(right.TraceId, out ChainFact? oldRight) && oldRight is not null
                    && !DimensionAnalysis.AreNeighboringChains(oldLeft, oldRight) && DimensionAnalysis.AreNeighboringChains(left, right)
                    && DimensionAnalysis.FindDuplicateWitnesses(left, right) is { } duplicates)
                {
                    LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Warning, nameof(DimensionPlan), $"#{left.TraceId}/#{right.TraceId}: moved axes became neighbours with {duplicates.Count} duplicate faces; owners unchanged", null);
                }
            }
        }
    }

    private static List<DimLine> ApplyAxisShifts(List<DimLine> lines, Dictionary<int, double> moved, DimLineContext scoring) =>
        [.. lines.Select(line => moved.TryGetValue(line.TraceId, out double shiftMm)
            ? scoring.WithWallAxisGap(line with
            {
                PerpOffset = line.PerpOffset + UnitManager.MmToFoot(shiftMm),
            })
            : line)];

    private static (Dictionary<int, double> Moved, List<Chain> Chains, PlanEvaluation Simulator, PlanKey Key, int Layouts) ShiftBlockingNeighborLines(PlanContext plan, List<Chain> chains, PlanEvaluation simulator, PlanKey viewBefore)
    {
        plan.Context.FineMovedAxes.Clear();
        var fineMoved = new Dictionary<int, double>();
        TextLayoutPreparation<ElementId> preparation = plan.Context.TextLayout.GetPreparation(plan.Document);
        (int blockedBefore, List<int> blockers) = FindBlockedFits(simulator.LastLayout, simulator.LastChainRanks);
        if (blockedBefore == 0 || blockers.Count == 0)
        {
            return (fineMoved, WithCandidateAxes(preparation, chains), simulator, viewBefore, 0);
        }

        List<Chain> currentChains = chains;
        PlanEvaluation currentEval = simulator;
        PlanKey currentKey = viewBefore;
        int[] all = [.. Enumerable.Range(0, chains.Count)];
        int layouts = 0;

        foreach (int chainIndex in blockers.OrderBy(index => chains[index].Line.TraceId))
        {
            if (blockedBefore == 0)
            {
                break;
            }

            Chain neighbor = currentChains[chainIndex];
            foreach ((double shiftMm, double minSpaceMm) in PlanEvaluation.FineNeighborShifts)
            {
                if (GetAxisRejectionReason(preparation, neighbor, shiftMm, new AxisRejectionOptions(MinSpaceMm: minSpaceMm)) is not null)
                {
                    break;
                }

                double shiftedPerp = neighbor.Prepared.Fact.PerpMm + (neighbor.Prepared.Sign * shiftMm);
                PlanEvaluation.Chain[] trialChains = [.. currentChains.Select(static c => c.Prepared)];
                trialChains[chainIndex] = neighbor.Prepared with { AxesMm = [neighbor.Prepared.Fact.PerpMm, shiftedPerp] };
                var trial = new PlanEvaluation(trialChains, TextLayoutPreparation<ElementId>.Forecast) { CaptureLayout = true };
                int[] choice = new int[trialChains.Length];
                choice[chainIndex] = 1;
                PlanKey trialKey = trial.EvaluatePlan(all, choice, layout: true);
                layouts += trial.LayoutEvaluations;
                if (!trialKey.PreservesBaseline(currentKey) || trialKey.U > currentKey.U || trialKey.C > currentKey.C || trialKey.X > currentKey.X)
                {
                    continue;
                }

                (int blockedAfter, _) = FindBlockedFits(trial.LastLayout, trial.LastChainRanks);
                if (blockedAfter < blockedBefore)
                {
                    fineMoved[neighbor.Line.TraceId] = shiftMm;
                    plan.Context.FineMovedAxes[neighbor.Line.TraceId] = shiftMm;
                    blockedBefore = blockedAfter;
                    List<DimLine> shiftedRooms = ApplyAxisShifts(plan.RoomLines, fineMoved, plan.Context.Scoring);
                    List<DimLine> shiftedPerimeter = ApplyAxisShifts(plan.PerimeterLines, fineMoved, plan.Context.Scoring);
                    currentChains = PrepareChains(plan.Context, shiftedPerimeter, shiftedRooms, candidates: false);
                    currentEval = new PlanEvaluation([.. currentChains.Select(static c => c.Prepared)], TextLayoutPreparation<ElementId>.Forecast) { CaptureLayout = true };
                    currentKey = currentEval.EvaluatePlan(all, new int[currentChains.Count], layout: true);
                    layouts += currentEval.LayoutEvaluations;
                    DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"#{neighbor.Line.TraceId} plan neighbor fit shift: +{FormatNumber(shiftMm)} mm");
                    break;
                }
            }
        }

        if (fineMoved.Count > 0)
        {
            List<DimLine> shiftedRooms = ApplyAxisShifts(plan.RoomLines, fineMoved, plan.Context.Scoring);
            List<DimLine> shiftedPerimeter = ApplyAxisShifts(plan.PerimeterLines, fineMoved, plan.Context.Scoring);
            currentChains = PrepareChains(plan.Context, shiftedPerimeter, shiftedRooms, candidates: true);
            currentEval = new PlanEvaluation([.. currentChains.Select(static c => c.Prepared)], TextLayoutPreparation<ElementId>.Forecast) { CaptureLayout = true };
            currentKey = currentEval.EvaluatePlan(all, new int[currentChains.Count], layout: true);
            layouts += currentEval.LayoutEvaluations;
            return (fineMoved, currentChains, currentEval, currentKey, layouts);
        }

        return (fineMoved, WithCandidateAxes(preparation, currentChains), currentEval, currentKey, layouts);
    }

    private static List<Chain> WithCandidateAxes(TextLayoutPreparation<ElementId> preparation, List<Chain> chains) =>
        [.. chains.Select(chain => chain with { Prepared = chain.Prepared with { AxesMm = BuildCandidateAxes(preparation, chain) } })];

    private static (int BlockedFits, List<int> BlockingChainIndexes) FindBlockedFits(
        (LayoutLabel[] Labels, IReadOnlyList<LabelQuad>[] Obstacles, int[] TraceIds, LabelLayoutResult Result)? layout, int[] chainRanks) =>
        PlanEvaluation.FindBlockedFitBlockers(layout is { } data ? (data.Labels, data.Result) : null, chainRanks);

    private static double CalculateFineShiftRows(IReadOnlyList<Chain> chains, IReadOnlyDictionary<int, double> fineMoved)
    {
        double rows = 0;
        for (int i = 0; i < chains.Count; i++)
        {
            if (fineMoved.TryGetValue(chains[i].Line.TraceId, out double shiftMm))
            {
                rows += Math.Abs(shiftMm) / chains[i].Prepared.RowPitchMm;
            }
        }

        return rows;
    }

    private static double[] BuildCandidateAxes(TextLayoutPreparation<ElementId> preparation, Chain chain, double priorShiftMm = 0)
    {
        double p0 = chain.Prepared.Fact.PerpMm;
        double sign = chain.Prepared.Sign;
        return PlanAxisPositions.BuildAxes(p0, sign, DimensionThresholds.PlanAxisRows, Allowed);

        bool Allowed(double shiftMm)
        {
            if (GetAxisRejectionReason(preparation, chain, shiftMm, new AxisRejectionOptions(PriorShiftMm: priorShiftMm)) is not string why)
            {
                return true;
            }

            DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"#{chain.Line.TraceId} plan axis +{FormatNumber(shiftMm)} mm: {why}");
            return false;
        }
    }

    private static string? GetAxisRejectionReason(TextLayoutPreparation<ElementId> preparation, Chain chain, double shiftMm, AxisRejectionOptions options = default)
    {
        ChainFact fact = chain.Prepared.Fact;
        DimLine probe = chain.Line;
        double p0 = fact.PerpMm;
        double sign = chain.Prepared.Sign;
        double frontMinMm = DimensionThresholds.ResolveRoomOffsetMm(probe.ShiftNormal.X, probe.ShiftNormal.Y) + chain.Prepared.RowPitchMm / 2;

        if (options.MinSpaceMm is null && (!PlanAxisPositions.IsAllowedShift(shiftMm) || options.PriorShiftMm + shiftMm > PlanAxisPositions.MaxShiftMm + 1e-6))
        {
            return options.PriorShiftMm + shiftMm > PlanAxisPositions.MaxShiftMm + 1e-6
                ? $"shift - total above {FormatNumber(PlanAxisPositions.MaxShiftMm)} mm"
                : "shift - outside forward 250 mm steps";
        }

        double p = p0 + (sign * shiftMm);
        foreach (WitnessFact witness in fact.Witnesses)
        {
            if (GetWitnessSide(witness, p) != GetWitnessSide(witness, p0))
            {
                double edge = new[] { witness.PerpMinMm, witness.PerpMaxMm }.First(bound => (bound - p0) * (bound - p) <= 0);
                double exitMm = Math.Abs(p - edge);
                if (exitMm > DimensionThresholds.CrossesToleranceMm)
                {
                    return $"crosses - face {witness.HostId}@{FormatNumber(witness.AlongMm)}, exit {FormatNumber(exitMm)} mm";
                }
            }
        }

        // Base count only when the shifted outline hits something: same verdict, half the work on clear axes.
        int hits = PlanEvaluation.CountOutlineObstacleHits(chain.Prepared, p);
        if (hits > 0 && PlanEvaluation.CountOutlineObstacleHits(chain.Prepared, p0) is var baseHits && hits > baseHits)
        {
            return $"body - obstacles {hits} > {baseHits}";
        }

        PlanWallAxes.Axis[] filteredObstacles = [.. chain.Obstacles.Where(wall => PlanEvaluation.IsRelevantObstacle(probe, wall))];
        DimLine[] filteredLines = [.. chain.DimensionLines.Where(other => !ReferenceEquals(probe, other) && (probe.TraceId <= 0 || probe.TraceId != other.TraceId) && PlanEvaluation.IsRelevantObstacle(probe, PlanWallAxes.ToAxis(other)))];
        if (options.MinSpaceMm is double requiredSpace)
        {
            if (!PlanWallAxes.HasPlacementClearance(probe, filteredObstacles, filteredLines, requiredSpace))
            {
                return $"space - clearance below {FormatNumber(requiredSpace)} mm";
            }
        }
        else if (PlanWallAxes.MeasureShiftDepthMm(probe, filteredObstacles, filteredLines) is int startDepthMm
            && startDepthMm != int.MaxValue && shiftMm >= startDepthMm)
        {
            return "obstacle - shift crosses mean depth";
        }

        int depthMm = PlanWallAxes.MeasureShiftDepthMm(probe, filteredObstacles, filteredLines, shiftMm);
        if (depthMm != int.MaxValue && depthMm < frontMinMm)
        {
            return $"obstacle - gap {FormatNumber(depthMm)} mm, need {FormatNumber(frontMinMm)} mm";
        }

        if (probe.IsPerimeter && !PlanWallAxes.AreAllWallAxesWithinLimit(probe.WallAxes ?? [], probe.PerpOffset + UnitManager.MmToFoot(shiftMm)))
        {
            return "wall - beyond perimeter wall axes";
        }

        ElementId? baseRoom = probe.IsPerimeter ? null : preparation.FindRoomAt(GetAxisMidpoint(fact, p0));
        bool baseInRooms = baseRoom is not null && probe.Rooms.Any(room => room.Id == baseRoom);
        return baseInRooms && preparation.FindRoomAt(GetAxisMidpoint(fact, p)) is var room && !probe.Rooms.Any(r => r.Id == room) ? "room" : null;
    }

    private static int GetWitnessSide(WitnessFact witness, double perpMm) => Math.Sign((perpMm - witness.PerpMinMm) * (perpMm - witness.PerpMaxMm));

    private static LabelPoint GetAxisMidpoint(ChainFact fact, double perpMm) =>
        GetPointAt(fact, (fact.AlongMinMm + fact.AlongMaxMm) / 2, perpMm);

    private static LabelPoint GetPointAt(ChainFact fact, double alongMm, double perpMm) =>
        (new LabelPoint(fact.Dx, fact.Dy) * UnitManager.MmToFoot(alongMm)) + (new LabelPoint(-fact.Dy, fact.Dx) * UnitManager.MmToFoot(perpMm));


    internal static string DescribePlanKey(PlanKey key) => $"U{key.U} C{key.C} X{key.X} H{key.H} D{key.D} R{key.R} M{FormatNumber(key.M)}" + (key.HasDepthViolation ? " depth-invalid" : "");

    private static string FormatNumber(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

}
