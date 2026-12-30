using Autodesk.Revit.DB;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Settings;
using AutoDimensionModule.TextLayout;
using AutoDimensionModule.Walls;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Planning;

internal static class DimensionPlan
{
    private const double ObstacleCellFt = 5;

    internal sealed record Result(RunLines Lines, PlanVerification.Forecast Verification, LabelLayoutReuse.Forecast? TextLayout);

    private sealed record Chain(DimLine Line, PlanEvaluation.Chain Prepared, IReadOnlyList<PlanWallAxes.Axis> Obstacles, IReadOnlyList<DimLine> DimensionLines, PlanWallAxes.Axis[] OwnWalls);

    internal static Result OptimizeLinePositions(DimensionRunContext context, RunLines lines, IReadOnlyList<PlanWallAxes.Axis> clearance)
    {
        (lines, List<Chain> chains, ChainFact[] original, PlanEvaluation.Result baseline, int gridLayouts) =
            RemoveReferences(context, lines);
        int[] all = [.. Enumerable.Range(0, chains.Count)];
        (RunLines fineLines, Dictionary<int, double> fineMoved, List<Chain> searchChains, PlanEvaluation searchSimulator, PlanKey searchBefore, int fineLayouts) =
            ShiftBlockingNeighborLines(context, lines, chains, baseline);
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
                choice => searchSimulator.EvaluatePlan(all, choice, layout: true).Key,
                choice => searchSimulator.ScreenPlan(all, choice), budget,
                (choice, limit) => searchSimulator.EvaluatePlan(all, choice, layout: true, abortUnresolved: limit).Key,
                (current, next) => searchSimulator.HasMoveClearance(current, next, clearance),
                choice => searchSimulator.FindFocus(all, choice),
                DimensionThresholds.PlanMaxChainProbes);
        layoutTime.Stop();
        var coarseMoved = new Dictionary<int, DimLine>();
        if (result.Key.PreservesBaseline(searchBefore))
        {
            for (int i = 0; i < searchChains.Count; i++)
            {
                searchSimulator.Current[i] = result.Choice[i];
                if (result.Choice[i] != 0)
                {
                    int traceId = searchChains[i].Line.TraceId;
                    coarseMoved[traceId] = searchChains[i].Prepared.GetLineAtAxis(result.Choice[i])!;
                }
            }
        }

        RunLines selected = ReplaceLines(fineLines, coarseMoved);
        DimensionChainRequests.RefreshPlacementScores(context, selected);
        Dictionary<int, DimLine> selectedLines = selected.PerimeterFirst.ToDictionary(static line => line.TraceId);
        PlanEvaluation.Chain[] depthBaseline = [.. searchChains.Select((chain, i) => chain.Prepared with
        {
            Source = selectedLines[chain.Line.TraceId],
            Fact = chain.Prepared.GetFactAtAxis(searchSimulator.Current[i]),
        })];
        HashSet<PlanMeasure> required = PlanCoverage.CollectMeasuredPairs(original);
        WarnNewNeighbourFaces(context, selected, original);
        RunLines merged = FinalCollinearMerge.Run(context, selected, clearance);
        DimensionChainRequests.RefreshPlacementScores(context, merged);
        (Result final, int finalLayouts) = Forecast(merged);

        int movedCount = 0;
        foreach (Chain chain in chains)
        {
            DimLine originalLine = chain.Line;
            DimLine moved = selectedLines[originalLine.TraceId];
            double net = UnitManager.FootToMm(moved.ProjectInto(originalLine).PerpOffset - originalLine.PerpOffset);
            if (Math.Abs(net) <= 1e-6)
            {
                continue;
            }

            movedCount++;
            DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"#{originalLine.TraceId} plan: axis {PlanFormat.Number(net)} mm");
        }

        string message = $"Placement: chains {chains.Count}, R0 {required.Count}, component whole view (independence unproved), axes moved {movedCount}; " +
            $"candidate states {result.Simulations} of {budget}, screens {result.Screens}, proven pruned {result.Pruned}; " +
            $"full layouts {searchSimulator.LayoutEvaluations + gridLayouts + finalLayouts}, reused {searchSimulator.LayoutCacheHits}, search {PlanFormat.Number(layoutTime.Elapsed.TotalMilliseconds)} ms; " +
            $"whole view {DescribePlanKey(baseline.Key)} -> {DescribePlanKey(final.Verification.Key)}, labels {final.Verification.Labels}, stop {result.Stop}; key time, ms: {searchSimulator.Times}";
        LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Information, nameof(DimensionPlan), message, null);
        return final;

        (Result Placement, int Layouts) Forecast(RunLines candidate)
        {
            (PlanEvaluation.Result evaluation, ChainFact[] facts, int layouts) = ForecastFixed(context, candidate, depthBaseline);
            HashSet<PlanMeasure> measured = PlanCoverage.CollectMeasuredPairs(facts);
            PlanKey key = evaluation.Key with
            {
                H = required.Count(measured.Contains),
                M = evaluation.Key.M + CalculateTotalShift(chains, candidate.PerimeterFirst, context.Scoring.TraceIds),
            };
            PlanEvaluation.Diagnostics diagnostics = evaluation.Details!;
            var verification = new PlanVerification.Forecast(key, diagnostics.Labels, original, diagnostics.Conflicts);
            LabelLayoutReuse.Forecast? text = diagnostics.Layout is { } layout
                ? new LabelLayoutReuse.Forecast(layout.Labels, layout.Obstacles, layout.TraceIds, layout.Result, facts)
                : null;
            return (new Result(candidate, verification, text), layouts);
        }
    }

    private static (RunLines Lines, List<Chain> Chains, ChainFact[] Required, PlanEvaluation.Result Evaluation, int Layouts) RemoveReferences(
        DimensionRunContext context, RunLines lines)
    {
        (List<DimensionPlacementRequest> requests, ChainFact[] facts) = DimensionChainRequests.PrepareRequestsAndFacts(context, lines);
        List<Chain> chains = PrepareChains(context, requests, facts);
        PlanGridRemoval.Result removal = PlanGridRemoval.Run([.. chains.Select(static chain => chain.Prepared)], TextLayoutPreparation<ElementId>.Forecast, PrepareTrial,
            message => DimLineJournal.LogStageMessage(DimLineStyles.Planning, message));
        PlanEvaluation.Result evaluation = removal.Evaluation;
        int layouts = removal.Layouts;
        if (removal.References.Where((kept, i) => kept.Length != facts[i].Witnesses.Count).Any())
        {
            DimLine[] remaining = [.. removal.Chains.Select(static chain => chain.Source!)];
            Dictionary<int, DimLine> retained = context.Scoring.RefreshCrowding(remaining).ToDictionary(static line => line.TraceId);
            lines = new RunLines(
                [.. lines.Rooms.Select(line => retained.TryGetValue(line.TraceId, out DimLine? source) ? source : line)],
                [.. lines.Perimeter.Select(line => retained.TryGetValue(line.TraceId, out DimLine? source) ? source : line)]);
            chains = PrepareChains(context, lines);
            (PlanEvaluation simulator, evaluation) = RebuildSimulator(chains, captureLayout: true);
            layouts += simulator.LayoutEvaluations;
        }
        return (lines, chains, removal.Required, evaluation, layouts);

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
            List<Chain> prepared = PrepareChains(context, [request], [fact]);
            return prepared[0].Prepared;
        }
    }

    private static List<Chain> PrepareChains(DimensionRunContext context, RunLines lines, IReadOnlyDictionary<int, double>? fineMoved = null)
    {
        (List<DimensionPlacementRequest> requests, ChainFact[] facts) = DimensionChainRequests.PrepareRequestsAndFacts(context, lines);
        return PrepareChains(context, requests, facts, fineMoved);
    }

    private static List<Chain> PrepareChains(DimensionRunContext context, IReadOnlyList<DimensionPlacementRequest> requests, IReadOnlyList<ChainFact> facts,
        IReadOnlyDictionary<int, double>? fineMoved = null)
    {
        TextLayoutPreparation<ElementId> preparation = context.TextLayout.GetPreparation();
        Dictionary<LabelObstacles, PlanXyIndex> indexes = context.ObstacleIndexes;
        DimLine[] dimensionLines = [.. requests.Select(static request => request.Source)];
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
            var positioned = new Dictionary<long, DimLine>();
            double priorShiftMm = fineMoved is not null && fineMoved.TryGetValue(request.Source.TraceId, out double prior) ? prior : 0;
            var data = new PlanEvaluation.Chain(fact, glyph, normal, rowPitchMm, sign == 0 ? 1 : sign, [fact.PerpMm], obstacles, index)
            {
                Source = request.Source,
                PositionAtShift = PositionAtShift,
                Rescore = line => DimensionChainRequests.CompleteRetainedSource(context, line, request.References.Faces),
                ShiftObstacles = context.Scoring.ShiftObstacles,
                ScoreObstacles = context.Scoring.GapObstacles,
            };
            var chain = new Chain(request.Source, data, context.Scoring.ShiftObstacles, dimensionLines,
                request.Source.OpposingParents.Length == 0 ? [] : [.. request.Source.BoundaryRawIds.SelectMany(id => context.Scoring.Own[id])]);
            if (fineMoved is not null)
            {
                chain = chain with { Prepared = data with { AxesMm = BuildCandidateAxes(preparation, chain, priorShiftMm) } };
            }
            chains.Add(chain);

            DimLine PositionAtShift(double shiftMm)
            {
                long key = (long)Math.Round(shiftMm * 1000);
                if (!positioned.TryGetValue(key, out DimLine? line))
                {
                    DimLine moved = PlanEvaluation.MoveLine(request.Source, shiftMm);
                    DimLine oriented = DimLineCrowding.OrientForText(moved, dimensionLines, context.Scoring.GapObstacles, stopAtSufficientGap: true);
                    line = context.Scoring.WithWallAxisGap(oriented);
                    positioned.Add(key, line);
                }
                return line;
            }
        }
        return chains;
    }

    private static (PlanEvaluation.Result Evaluation, ChainFact[] Facts, int FullLayouts) ForecastFixed(DimensionRunContext context, RunLines lines, IReadOnlyList<PlanEvaluation.Chain> depthBaseline)
    {
        List<Chain> chains = PrepareChains(context, lines);
        int[] order = DimensionAnalysis.PlacementOrder([.. chains.Select(static chain => chain.Prepared.Fact)]);
        chains = [.. order.Select(index => chains[index])];
        (PlanEvaluation simulator, PlanEvaluation.Result evaluation) = RebuildSimulator(chains, captureLayout: true, depthBaseline, context.Scoring.TraceIds);
        return (evaluation, [.. chains.Select(static chain => chain.Prepared.Fact)], simulator.LayoutEvaluations);
    }

    // «Пересобери симулятор по цепочкам и оцени нулевой выбор» — один ритуал для всех прогонов, где линии пересобраны:
    // поиск, прогнозы и проверки стартуют с нулевой расстановки, layout нужен прогнозу текста и проверкам.
    private static (PlanEvaluation Simulator, PlanEvaluation.Result Evaluation) RebuildSimulator(
        IReadOnlyList<Chain> chains, bool captureLayout,
        IReadOnlyList<PlanEvaluation.Chain>? depthBaseline = null, TraceIds? traceIds = null)
    {
        var simulator = new PlanEvaluation([.. chains.Select(static chain => chain.Prepared)], TextLayoutPreparation<ElementId>.Forecast, depthBaseline, traceIds)
        {
            CaptureLayout = captureLayout,
        };
        int[] all = [.. Enumerable.Range(0, chains.Count)];
        return (simulator, simulator.EvaluatePlan(all, new int[chains.Count], layout: true));
    }

    private static double CalculateTotalShift(List<Chain> original, List<DimLine> final, TraceIds traceIds)
    {
        double total = 0;
        foreach (Chain before in original)
        {
            DimLine? after = final.FirstOrDefault(line => traceIds.DescendsFrom(line.TraceId, before.Line.TraceId));
            if (after is not null)
            {
                double shift = UnitManager.FootToMm(after.ProjectInto(before.Line).PerpOffset - before.Line.PerpOffset);
                total += Math.Abs(shift) / before.Prepared.RowPitchMm;
            }
        }
        return total;
    }

    private static void WarnNewNeighbourFaces(DimensionRunContext context, RunLines lines, ChainFact[] original)
    {
        (List<DimensionPlacementRequest> requests, ChainFact[] facts) = DimensionChainRequests.PrepareRequestsAndFacts(context, lines);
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

    private static RunLines ReplaceLines(RunLines lines, IReadOnlyDictionary<int, DimLine> replacements)
    {
        return new([.. lines.Rooms.Select(Replace)], [.. lines.Perimeter.Select(Replace)]);

        DimLine Replace(DimLine line) => replacements.TryGetValue(line.TraceId, out DimLine? replacement) ? replacement : line;
    }

    private static (RunLines Lines, Dictionary<int, double> Moved, List<Chain> Chains, PlanEvaluation Simulator, PlanKey Key, int Layouts) ShiftBlockingNeighborLines(
        DimensionRunContext context, RunLines lines, List<Chain> chains, PlanEvaluation.Result baseline)
    {
        var fineMoved = new Dictionary<int, double>();
        TextLayoutPreparation<ElementId> preparation = context.TextLayout.GetPreparation();
        (int blockedBefore, List<int> blockers) = FindBlockedFits(baseline);
        List<Chain> currentChains = chains;
        PlanKey currentKey = baseline.Key;
        int[] all = [.. Enumerable.Range(0, chains.Count)];
        int layouts = 0;

        int[] orderedBlockers = [.. blockers.OrderBy(index => chains[index].Line.TraceId)];
        for (int b = 0; b < orderedBlockers.Length && blockedBefore > 0; b++)
        {
            int chainIndex = orderedBlockers[b];
            Chain neighbor = currentChains[chainIndex];
            (double ShiftMm, int Blocked)? best = FindBestNeighborShift(
                preparation, currentChains, chainIndex, all, currentKey, blockedBefore, out int trialLayouts);
            layouts += trialLayouts;

            if (best is { } selected)
            {
                blockedBefore = selected.Blocked;
                DimLine moved = neighbor.Prepared.PositionAtShift!(selected.ShiftMm);
                fineMoved[moved.TraceId] = selected.ShiftMm * Math.Sign(moved.ShiftNormal.DotProduct(neighbor.Line.ShiftNormal));
                lines = ReplaceLines(lines, new Dictionary<int, DimLine> { [moved.TraceId] = moved });
                DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"#{neighbor.Line.TraceId} plan neighbor fit shift: {PlanFormat.Shift(selected.ShiftMm)} mm");
                if (blockedBefore > 0 && b + 1 < orderedBlockers.Length)
                {
                    currentChains = PrepareChains(context, lines);
                    (PlanEvaluation currentEval, PlanEvaluation.Result currentResult) = RebuildSimulator(currentChains, captureLayout: false);
                    currentKey = currentResult.Key;
                    layouts += currentEval.LayoutEvaluations;
                }
            }
        }

        List<Chain> candidateChains = fineMoved.Count > 0
            ? PrepareChains(context, lines, fineMoved)
            : WithCandidateAxes(preparation, currentChains);
        (PlanEvaluation evaluation, PlanEvaluation.Result zero) = RebuildSimulator(candidateChains, captureLayout: true);
        return (lines, fineMoved, candidateChains, evaluation, zero.Key, layouts + evaluation.LayoutEvaluations);
    }

    private static (double ShiftMm, int Blocked)? FindBestNeighborShift(
        TextLayoutPreparation<ElementId> preparation,
        List<Chain> currentChains,
        int chainIndex,
        int[] all,
        PlanKey currentKey,
        int blockedBefore,
        out int trialLayouts)
    {
        Chain neighbor = currentChains[chainIndex];
        var allowed = new List<double>();
        foreach (int side in (ReadOnlySpan<int>)[1, -1])
        {
            foreach (double distanceMm in PlanEvaluation.FineNeighborShifts)
            {
                double shiftMm = side * distanceMm;
                if (GetAxisRejectionReason(preparation, neighbor, shiftMm, minSpaceMm: 10 * distanceMm) is not null)
                {
                    break;
                }

                allowed.Add(shiftMm);
            }
        }

        if (allowed.Count == 0)
        {
            trialLayouts = 0;
            return null;
        }

        allowed.Sort(static (a, b) => (Math.Abs(a), -a).CompareTo((Math.Abs(b), -b)));

        double p0 = neighbor.Prepared.Fact.PerpMm;
        double sign = neighbor.Prepared.Sign;
        double[] axesMm = [p0, .. allowed.Select(shiftMm => p0 + (sign * shiftMm))];
        PlanEvaluation.Chain[] trialChains = [.. currentChains.Select(static chain => chain.Prepared)];
        trialChains[chainIndex] = neighbor.Prepared with { AxesMm = axesMm };
        var trial = new PlanEvaluation(trialChains, TextLayoutPreparation<ElementId>.Forecast) { CaptureLayout = true };
        int[] choice = new int[trialChains.Length];
        (double ShiftMm, int Blocked)? best = null;
        for (int k = 0; k < allowed.Count; k++)
        {
            double shiftMm = allowed[k];
            double distanceMm = Math.Abs(shiftMm);
            if (best is { } existing && (existing.Blocked == 0 || distanceMm > Math.Abs(existing.ShiftMm)))
            {
                break;
            }

            choice[chainIndex] = k + 1;
            PlanEvaluation.Result trialResult = trial.EvaluatePlan(all, choice, layout: true);
            if (!trialResult.Key.PreservesBaseline(currentKey))
            {
                continue;
            }

            (int blockedAfter, _) = FindBlockedFits(trialResult);
            if (blockedAfter >= blockedBefore)
            {
                continue;
            }

            if (best is not { } previous || (distanceMm, blockedAfter).CompareTo((Math.Abs(previous.ShiftMm), previous.Blocked)) < 0)
            {
                best = (shiftMm, blockedAfter);
            }
        }

        trialLayouts = trial.LayoutEvaluations;
        return best;
    }

    private static List<Chain> WithCandidateAxes(TextLayoutPreparation<ElementId> preparation, List<Chain> chains) =>
        [.. chains.Select(chain => chain with { Prepared = chain.Prepared with { AxesMm = BuildCandidateAxes(preparation, chain) } })];

    private static (int BlockedFits, List<int> BlockingChainIndexes) FindBlockedFits(PlanEvaluation.Result evaluation) =>
        evaluation.Details is { Layout: { } layout } details
            ? PlanEvaluation.FindBlockedFitBlockers((layout.Labels, layout.Result), details.ChainRanks)
            : (0, []);

    private static double[] BuildCandidateAxes(TextLayoutPreparation<ElementId> preparation, Chain chain, double priorShiftMm = 0)
    {
        double p0 = chain.Prepared.Fact.PerpMm;
        double sign = chain.Prepared.Sign;
        bool log = DimLineJournal.IsStageLogEnabled(DimLineStyles.Planning);
        List<(double Shift, string Reason)>? rejected = null;
        double[] axes = PlanAxisPositions.BuildAxes(p0, sign, DimensionThresholds.PlanAxisRows, Allowed);
        if (rejected is not null)
        {
            foreach (var group in rejected.GroupBy(static miss => miss.Reason))
            {
                string shifts = string.Join(", ", group.Select(static miss => PlanFormat.Shift(miss.Shift)));
                DimLineJournal.LogStageMessageOnce(DimLineStyles.Planning, $"#{chain.Line.TraceId} plan axis {shifts} mm: {group.Key}");
            }
        }

        return axes;

        bool Allowed(double shiftMm)
        {
            string? why = Math.Abs(priorShiftMm + shiftMm) > PlanAxisPositions.MaxShiftMm + 1e-6
                ? $"shift - total above {PlanFormat.Number(PlanAxisPositions.MaxShiftMm)} mm"
                : GetAxisRejectionReason(preparation, chain, shiftMm);
            if (why is null)
            {
                return true;
            }

            if (log)
            {
                (rejected ??= []).Add((shiftMm, why));
            }

            return false;
        }
    }

    private static string? GetAxisRejectionReason(TextLayoutPreparation<ElementId> preparation, Chain chain, double shiftMm, double? minSpaceMm = null)
    {
        ChainFact fact = chain.Prepared.Fact;
        DimLine original = chain.Line;
        int side = shiftMm < 0 ? -1 : 1;
        DimLine probe = side < 0 ? DimLineCrowding.ReverseNormal(original) : original;
        double p0 = fact.PerpMm;
        double sign = chain.Prepared.Sign;
        double distanceMm = Math.Abs(shiftMm);

        double p = p0 + (sign * shiftMm);
        foreach (WitnessFact witness in fact.Witnesses)
        {
            if (GetWitnessSide(witness, p) != GetWitnessSide(witness, p0))
            {
                double edge = new[] { witness.PerpMinMm, witness.PerpMaxMm }.First(bound => (bound - p0) * (bound - p) <= 0);
                double exitMm = Math.Abs(p - edge);
                if (exitMm > DimensionThresholds.CrossesToleranceMm)
                {
                    return $"crosses - face {witness.HostId}@{PlanFormat.Number(witness.AlongMm)}, exit {PlanFormat.Number(exitMm)} mm";
                }
            }
        }

        // Base count only when the shifted outline hits something: same verdict, half the work on clear axes.
        DimLine target = chain.Prepared.PositionAtShift!(shiftMm);
        if (chain.OwnWalls.Length > 0 && RoomMergePair.GetPlacementWallRejection(target, chain.OwnWalls) is string miss)
        {
            if (minSpaceMm.HasValue)
            {
                DimLineJournal.LogStageMessageOnce(DimLineStyles.Planning, $"#{original.TraceId} plan neighbor {PlanFormat.Shift(shiftMm)} mm: {miss}");
            }
            return miss;
        }

        int textSide = target.ShiftNormal.DotProduct(original.ShiftNormal) < 0 ? -1 : 1;
        int hits = PlanEvaluation.CountOutlineObstacleHits(chain.Prepared, p, textSide);
        if (hits > 0 && PlanEvaluation.CountOutlineObstacleHits(chain.Prepared, p0) is var baseHits && hits > baseHits)
        {
            return $"body - obstacles {hits} > {baseHits}";
        }

        PlanWallAxes.Axis[] filteredObstacles = [.. chain.Obstacles.Where(wall => PlanEvaluation.IsRelevantObstacle(original, wall))];
        DimLine[] filteredLines = [.. chain.DimensionLines.Where(other => !ReferenceEquals(original, other) && PlanEvaluation.IsRelevantObstacle(original, PlanWallAxes.ToAxis(other)))];
        if (minSpaceMm is double requiredSpace)
        {
            if (!PlanWallAxes.HasPlacementClearance(probe, filteredObstacles, filteredLines, requiredSpace))
            {
                return $"space - clearance below {PlanFormat.Number(requiredSpace)} mm";
            }
        }
        else if (PlanWallAxes.MeasureShiftDepthMm(probe, filteredObstacles, filteredLines) is int startDepthMm
            && startDepthMm != int.MaxValue && distanceMm >= startDepthMm)
        {
            return "obstacle - shift crosses mean depth";
        }

        double frontMinMm = DimensionThresholds.ResolveRoomOffsetMm(target.ShiftNormal.X, target.ShiftNormal.Y) + chain.Prepared.RowPitchMm / 2;
        int depthMm = PlanWallAxes.MeasureShiftDepthMm(target, filteredObstacles, filteredLines);
        if (depthMm != int.MaxValue && depthMm < frontMinMm)
        {
            return $"obstacle - gap {PlanFormat.Number(depthMm)} mm, need {PlanFormat.Number(frontMinMm)} mm";
        }

        if (original.IsPerimeter && !PlanWallAxes.AreAllWallAxesWithinLimit(original.WallAxes ?? [], original.PerpOffset + UnitManager.MmToFoot(shiftMm)))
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


    private static string DescribePlanKey(PlanKey key) => $"U{key.U} C{key.C} X{key.X} H{key.H} D{key.D} R{key.R} M{PlanFormat.Number(key.M)}" + (key.HasDepthViolation ? " depth-invalid" : "");
}
