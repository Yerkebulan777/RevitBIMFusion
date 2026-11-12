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
    private const double BodyEndMarginMm = 50;
    private const double BodyHalfThicknessMm = 1;
    private const double ObstacleCellFt = 5;

    private sealed record Chain(DimLine Line, PlanEvaluation.Chain Prepared, IReadOnlyList<PlanWallAxes.Axis> Obstacles, IReadOnlyList<DimLine> DimensionLines);

    internal static (List<DimLine> Rooms, List<DimLine> Perimeter) OptimizeLinePositions(Document document, DimensionRunContext context, List<DimLine> perimeterLines, List<DimLine> roomLines, IReadOnlyList<PlanWallAxes.Axis> clearance)
    {
        (roomLines, perimeterLines, List<Chain> chains, PlanGridRemoval.Result grids, PlanEvaluation simulator, PlanKey viewBefore, int gridLayouts) =
            RemoveReferences(context, document, perimeterLines, roomLines);
        int[] all = [.. Enumerable.Range(0, chains.Count)];
        PlanChain[] planChains = [.. chains.Select(chain => new PlanChain(chain.Line.TraceId, chain.Prepared.AxesMm, chain.Prepared.RowPitchMm)
        {
            Score = chain.Line.Score?.Total ?? 0,
            ShiftPriority = chain.Line.ShiftScore,
        })];
        int budget = DimensionThresholds.PlanMaxSimulations;
        var layoutTime = System.Diagnostics.Stopwatch.StartNew();
        // The full view is one interacting component until leader/repair reach proves smaller independent groups.
        PlanResult result = viewBefore.U == 0 && viewBefore.C == 0
            ? new PlanResult(new int[chains.Count], viewBefore, viewBefore, "no text problems", 0, 0)
            : PlanSearch.FindBestAxisPositions(planChains, [],
                choice => simulator.EvaluatePlan(all, choice, layout: true),
                choice => simulator.ScreenPlan(all, choice), budget,
                (choice, limit) => simulator.EvaluatePlan(all, choice, layout: true, abortUnresolved: limit),
                (current, next) => simulator.HasMoveClearance(current, next, clearance),
                choice => simulator.FindFocus(all, choice),
                DimensionThresholds.PlanMaxChainProbes);
        layoutTime.Stop();
        var moved = new Dictionary<int, double>();
        if (result.Key.PreservesBaseline(viewBefore))
        {
            for (int i = 0; i < chains.Count; i++)
            {
                simulator.Current[i] = result.Choice[i];
                if (result.Choice[i] != 0)
                {
                    moved[chains[i].Line.TraceId] = chains[i].Prepared.CalculateShiftMm(result.Choice[i]);
                }
            }
        }

        List<DimLine> selectedRooms = ApplyAxisShifts(roomLines, moved, context.Scoring);
        List<DimLine> selectedPerimeter = ApplyAxisShifts(perimeterLines, moved, context.Scoring);
        DimensionPlacement.RefreshPlacementScores(context, selectedPerimeter, selectedRooms);
        Dictionary<int, DimLine> selectedLines = selectedPerimeter.Concat(selectedRooms).ToDictionary(static line => line.TraceId);
        PlanEvaluation.Chain[] depthBaseline = [.. chains.Select((chain, i) => chain.Prepared with
        {
            Source = selectedLines[chain.Line.TraceId],
            Fact = chain.Prepared.GetFactAtAxis(simulator.Current[i]),
        })];
        ChainFact[] original = grids.Required;
        HashSet<PlanMeasure> required = PlanCoverage.CollectMeasuredPairs(original);
        WarnNewNeighbourFaces(context, selectedPerimeter, selectedRooms, original);
        (List<DimLine> mergedRooms, List<DimLine> mergedPerimeter) = DimensionPlacement.MergeFinalCollinear(context, selectedRooms, selectedPerimeter, original, clearance);
        DimensionPlacement.RefreshPlacementScores(context, mergedPerimeter, mergedRooms);
        var final = ForecastFixed(document, context, mergedPerimeter, mergedRooms, depthBaseline);
        int finalLayouts = final.FullLayouts;
        PlanKey selectedKey = moved.Count == 0 ? viewBefore : result.Key;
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
            $"full layouts {simulator.LayoutEvaluations + gridLayouts + finalLayouts}, reused {simulator.LayoutCacheHits}, search {FormatNumber(layoutTime.Elapsed.TotalMilliseconds)} ms; " +
            $"whole view {DescribePlanKey(viewBefore)} -> {DescribePlanKey(key)}, labels {final.Labels}, stop {result.Stop}; key time, ms: {simulator.Times}";
        LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Information, nameof(DimensionPlan), message, null);
        context.TextLayout.SetForecast(new PlanVerification.Forecast(key, final.Labels, original, final.Conflicts), final.Layout, final.Facts);
        return (mergedRooms, mergedPerimeter);

        int CountRetained(ChainFact[] actual) => required.Count(PlanCoverage.CollectMeasuredPairs(actual).Contains);
    }

    private static (List<DimLine> Rooms, List<DimLine> Perimeter, List<Chain> Chains, PlanGridRemoval.Result Removal, PlanEvaluation Evaluation, PlanKey Key, int Layouts) RemoveReferences(
        DimensionRunContext context, Document document, List<DimLine> perimeterLines, List<DimLine> roomLines)
    {
        TextLayoutPreparation<ElementId> preparation = context.TextLayout.GetPreparation(document);
        (List<DimensionPlacementRequest> requests, ChainFact[] facts) = DimensionPlacement.PrepareRequestsAndFacts(context, perimeterLines, roomLines);
        List<Chain> chains = PrepareChains(context, requests, facts, candidates: true);
        PlanGridRemoval.Result removal = PlanGridRemoval.Run([.. chains.Select(static chain => chain.Prepared)], preparation.Forecast, PrepareTrial,
            message => DimLineJournal.LogStageMessage(DimLineStyles.Planning, message));
        PlanEvaluation simulator = removal.Evaluation;
        PlanKey key = removal.Key;
        int layouts = removal.Layouts - simulator.LayoutEvaluations;
        if (removal.References.Where((kept, i) => kept.Length != facts[i].Witnesses.Count).Any())
        {
            for (int i = 0; i < chains.Count; i++)
            {
                DimLine source = removal.Chains[i].Source!;
                context.Prepared[source.TraceId] = requests[i].References with { Faces = [.. removal.References[i].Select(k => requests[i].References.Faces[k])] };
            }
            DimLine[] remaining = [.. removal.Chains.Select(static chain => chain.Source!)];
            Dictionary<int, DimLine> retained = DimLineCrowding.RecalculateCrowdingAndCrossings(remaining, context.Scoring.GapObstacles).ToDictionary(static line => line.TraceId);
            roomLines = [.. roomLines.Select(line => retained.TryGetValue(line.TraceId, out DimLine? source) ? source : line)];
            perimeterLines = [.. perimeterLines.Select(line => retained.TryGetValue(line.TraceId, out DimLine? source) ? source : line)];
            int[] all = [.. Enumerable.Range(0, chains.Count)];
            chains = PrepareChains(context, perimeterLines, roomLines, candidates: true);
            layouts = removal.Layouts;
            simulator = new PlanEvaluation([.. chains.Select(static chain => chain.Prepared)], preparation.Forecast);
            key = simulator.EvaluatePlan(all, new int[chains.Count], layout: true);
        }
        return (roomLines, perimeterLines, chains, removal, simulator, key, layouts);

        PlanEvaluation.Chain? PrepareTrial(int chain, int[] references, IReadOnlyList<PlanEvaluation.Chain> current)
        {
            DimLine[] neighbours = [.. current.Select(static item => item.Source!)];
            DimensionPlacementRequest? retained = DimensionPlacement.PrepareGridRemovalRequest(context, requests[chain], chains[chain].Prepared.Fact, references, neighbours);
            if (retained is not { } request)
            {
                return null;
            }
            using Line geometry = request.Line;
            ChainFact fact = DimensionPlacement.CreateChainFact(context, request, chain);
            List<Chain> prepared = PrepareChains(context, [request], [fact], candidates: false);
            return prepared[0].Prepared;
        }
    }

    private static List<Chain> PrepareChains(DimensionRunContext context, List<DimLine> perimeterLines, List<DimLine> roomLines, bool candidates)
    {
        (List<DimensionPlacementRequest> requests, ChainFact[] facts) = DimensionPlacement.PrepareRequestsAndFacts(context, perimeterLines, roomLines);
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
                index = new PlanXyIndex(ObstacleCellFt);
                for (int k = 0; k < obstacles.Frames.Count; k++)
                {
                    index.Add(k, obstacles.Frames[k].Bounds);
                }
                indexes.Add(obstacles, index);
            }

            XYZ shift = request.Source.ShiftNormal.IsZeroLength() ? new XYZ(-fact.Dy, fact.Dx, 0) : request.Source.ShiftNormal.Normalize();
            var normal = new LabelPoint(shift.X, shift.Y);
            var data = new PlanEvaluation.Chain(fact, glyph, normal, rowPitchMm, sign == 0 ? 1 : sign, [fact.PerpMm], obstacles, index)
            {
                Source = request.Source,
                Rescore = line => DimensionPlacement.CompleteRetainedSource(context, line, request.References.Faces),
                ShiftObstacles = context.Scoring.ShiftObstacles,
                ScoreObstacles = context.Scoring.GapObstacles,
            };
            var chain = new Chain(request.Source, data, context.Scoring.ShiftObstacles, dimensionLines);
            chains.Add(candidates ? chain with { Prepared = data with { AxesMm = BuildCandidateAxes(preparation, chain) } } : chain);
        }
        return chains;
    }

    internal static (PlanKey? Key, int Layouts) EvaluateFixedRequests(DimensionRunContext context, IReadOnlyList<DimensionPlacementRequest> requests, ChainFact[] facts)
    {
        List<Chain> chains = PrepareChains(context, requests, facts, candidates: false);
        var simulator = new PlanEvaluation(chains.Select(static chain => chain.Prepared).ToArray(), context.TextLayout.GetPreparation(context.Scoring.View.Document).Forecast);
        int[] all = [.. Enumerable.Range(0, chains.Count)];
        PlanKey key = simulator.EvaluatePlan(all, new int[chains.Count], layout: true);
        return (key, simulator.LayoutEvaluations);
    }

    private static (PlanKey Key, int Labels, ConflictReport Conflicts, ChainFact[] Facts, int FullLayouts, (LayoutLabel[] Labels, IReadOnlyList<LabelQuad>[] Obstacles, int[] TraceIds, LabelLayoutResult Result)? Layout) ForecastFixed(Document document, DimensionRunContext context, List<DimLine> perimeterLines, List<DimLine> roomLines, IReadOnlyList<PlanEvaluation.Chain> depthBaseline)
    {
        List<Chain> chains = PrepareChains(context, perimeterLines, roomLines, candidates: false);
        int[] order = DimensionAnalysis.PlacementOrder([.. chains.Select(static chain => chain.Prepared.Fact)]);
        chains = [.. order.Select(index => chains[index])];
        var simulator = new PlanEvaluation(chains.Select(static chain => chain.Prepared).ToArray(), context.TextLayout.GetPreparation(document).Forecast, depthBaseline, context.Scoring.TraceIds) { CaptureLayout = true };
        int[] all = [.. Enumerable.Range(0, chains.Count)];
        PlanKey key = simulator.EvaluatePlan(all, new int[chains.Count], layout: true);
        return (key, simulator.LastLabels, simulator.LastConflicts, [.. chains.Select(static chain => chain.Prepared.Fact)], simulator.LayoutEvaluations, simulator.LastLayout);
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
        (List<DimensionPlacementRequest> requests, ChainFact[] facts) = DimensionPlacement.PrepareRequestsAndFacts(context, perimeterLines, roomLines);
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

    private static double[] BuildCandidateAxes(TextLayoutPreparation<ElementId> preparation, Chain chain)
    {
        ChainFact fact = chain.Prepared.Fact;
        DimLine line = chain.Line;
        double p0 = fact.PerpMm;
        int baseHits = CountAxisObstacleHits(chain, p0);
        ElementId? baseRoom = line.IsPerimeter ? null : preparation.FindRoomAt(GetAxisMidpoint(fact, p0));
        bool baseInRooms = baseRoom is not null && line.Rooms.Any(room => room.Id == baseRoom);
        PlanWallAxes.Axis[]? filteredObstacles = null;
        DimLine[]? filteredLines = null;
        double[] forward = BuildSide(line, chain.Prepared.Sign, "+");
        if (!line.NoShift)
        {
            return forward;
        }

        // Без нормали сдвига линия двигается в обе стороны; обратная сторона проверяется как развёрнутая линия.
        DimLine reversed = line with { ShiftNormal = line.ShiftNormal.Negate(), PerpOffset = -line.PerpOffset };
        return [.. forward, .. BuildSide(reversed, -chain.Prepared.Sign, "-").Skip(1)];

        double[] BuildSide(DimLine probe, double sign, string mark)
        {
            double frontMinMm = DimensionThresholds.ResolveRoomOffsetMm(probe.ShiftNormal.X, probe.ShiftNormal.Y) + chain.Prepared.RowPitchMm / 2;
            int? initialDepthMm = null;
            return PlanAxisPositions.BuildAxes(p0, sign, DimensionThresholds.PlanAxisRows, Allowed);

            bool Allowed(double shiftMm)
            {
                if (GetAxisRejectionReason(probe, sign, frontMinMm, ref initialDepthMm, shiftMm) is not string why)
                {
                    return true;
                }
                DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"#{chain.Line.TraceId} plan axis {mark}{FormatNumber(shiftMm)} mm: {why}");
                return false;
            }
        }

        string? GetAxisRejectionReason(DimLine probe, double sign, double frontMinMm, ref int? initialDepthMm, double shiftMm)
        {
            if (!PlanAxisPositions.IsAllowedShift(shiftMm))
            {
                return "shift - outside forward 250 mm steps";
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

            if (CountAxisObstacleHits(chain, p) is var hits && hits > baseHits)
            {
                return $"body - obstacles {hits} > {baseHits}";
            }

            filteredObstacles ??= [.. chain.Obstacles.Where(wall => PlanEvaluation.IsRelevantObstacle(probe, wall))];
            filteredLines ??= [.. chain.DimensionLines.Where(other => !ReferenceEquals(probe, other) && (probe.TraceId <= 0 || probe.TraceId != other.TraceId) && PlanEvaluation.IsRelevantObstacle(probe, PlanWallAxes.ToAxis(other)))];
            int startDepthMm = initialDepthMm ??= PlanWallAxes.MeasureShiftDepthMm(probe, filteredObstacles, filteredLines);
            if (startDepthMm != int.MaxValue && shiftMm >= startDepthMm)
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

            return baseInRooms && preparation.FindRoomAt(GetAxisMidpoint(fact, p)) is var room && !probe.Rooms.Any(r => r.Id == room) ? "room" : null;
        }
    }

    private static int GetWitnessSide(WitnessFact witness, double perpMm) => Math.Sign((perpMm - witness.PerpMinMm) * (perpMm - witness.PerpMaxMm));

    private static LabelPoint GetAxisMidpoint(ChainFact fact, double perpMm) =>
        GetPointAt(fact, (fact.AlongMinMm + fact.AlongMaxMm) / 2, perpMm);

    private static LabelPoint GetPointAt(ChainFact fact, double alongMm, double perpMm) =>
        (new LabelPoint(fact.Dx, fact.Dy) * UnitManager.MmToFoot(alongMm)) + (new LabelPoint(-fact.Dy, fact.Dx) * UnitManager.MmToFoot(perpMm));

    private static int CountAxisObstacleHits(Chain chain, double perpMm)
    {
        ChainFact fact = chain.Prepared.Fact;
        double halfMm = (fact.LengthMm / 2) - BodyEndMarginMm;
        if (halfMm <= 0)
        {
            return 0;
        }

        var axis = new LabelQuad(GetAxisMidpoint(fact, perpMm), new LabelPoint(fact.Dx, fact.Dy), UnitManager.MmToFoot(halfMm), UnitManager.MmToFoot(BodyHalfThicknessMm));
        int hits = 0;
        chain.Prepared.ObstacleIndex.Visit(axis.Bounds, k => hits += axis.Intersects(chain.Prepared.Obstacles.Frames[k]) ? 1 : 0);
        return hits;
    }


    internal static string DescribePlanKey(PlanKey key) => $"U{key.U} C{key.C} X{key.X} H{key.H} D{key.D} R{key.R} M{FormatNumber(key.M)}" + (key.HasDepthViolation ? " depth-invalid" : "");

    private static string FormatNumber(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

}
