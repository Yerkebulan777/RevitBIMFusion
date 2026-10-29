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

    private sealed record Chain(DimLine Line, PlanEvaluation.Chain Prepared);

    internal static (List<DimLine> Rooms, List<DimLine> Perimeter, PlanKey Forecast, int Labels, ChainFact[] R0Chains, ConflictReport Conflicts) OptimizeLinePositions(Document document, DimensionRunContext context, List<DimLine> perimeterLines, List<DimLine> roomLines)
    {
        TextLayoutPreparation<ElementId> preparation = context.TextLayout.GetPreparation(document);
        List<Chain> chains = PrepareChains(context, perimeterLines, roomLines, candidates: true);
        AddTrackAxes(chains, context.Scoring, preparation);
        var simulator = new PlanEvaluation(chains.Select(static chain => chain.Prepared).ToArray(), preparation.Forecast);
        int[] all = [.. Enumerable.Range(0, chains.Count)];
        PlanKey viewBefore = simulator.EvaluatePlan(all, new int[chains.Count], layout: true);
        XyBox[] zones = [.. chains.Select((chain, i) => BuildCandidateZone(chain, simulator.GetMaximumLabelWidthMm(i)))];
        List<(int A, int B)> pairs = [.. all.SelectMany(a => all.Where(b => b > a && zones[a].Overlaps(zones[b])).Select(b => (a, b)))];
        foreach ((int a, int b) in simulator.LastBlockedPairs)
        {
            var pair = (Math.Min(a, b), Math.Max(a, b));
            if (pair.Item1 != pair.Item2 && !pairs.Contains(pair))
            {
                pairs.Add(pair);
            }
        }

        PlanChain[] planChains = [.. chains.Select(chain => new PlanChain(chain.Line.TraceId, chain.Prepared.AxesMm, chain.Prepared.RowPitchMm) { Score = chain.Line.Score?.Total ?? 0 })];
        int budget = DimensionThresholds.PlanMaxSimulations;
        _ = LabelBatchLayout.TakeTotals();
        var layoutTime = System.Diagnostics.Stopwatch.StartNew();
        // The full view is one interacting component until leader/repair reach proves smaller independent groups.
        PlanResult result = viewBefore.U == 0 && viewBefore.C == 0
            ? new PlanResult(new int[chains.Count], viewBefore, viewBefore, "no text problems", 0, 0)
            : PlanSearch.FindBestAxisPositions(planChains, pairs,
                choice => simulator.EvaluatePlan(all, choice, layout: true),
                choice => simulator.ScreenPlan(all, choice), budget, DimensionThresholds.PlanMaxPasses,
                (choice, limit) => simulator.EvaluatePlan(all, choice, layout: true, abortUnresolved: limit));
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

        List<DimLine> selectedRooms = ApplyAxisShifts(roomLines, moved);
        List<DimLine> selectedPerimeter = ApplyAxisShifts(perimeterLines, moved);
        ChainFact[] original = simulator.R0Chains;
        HashSet<PlanMeasure> required = PlanCoverage.CollectMeasuredPairs(original);
        WarnNewNeighbourFaces(context, selectedPerimeter, selectedRooms, original);
        (List<DimLine> mergedRooms, List<DimLine> mergedPerimeter) = DimensionPlacement.MergeFinalCollinear(context, selectedRooms, selectedPerimeter, original);
        var final = ForecastFixed(document, context, mergedPerimeter, mergedRooms);
        int finalLayouts = final.FullLayouts;
        PlanKey selectedKey = moved.Count == 0 ? viewBefore : result.Key;
        PlanKey key = final.Key with { H = CountRetained(final.Facts), M = final.Key.M + CalculateTotalShift(chains, [.. mergedPerimeter, .. mergedRooms], context.Scoring.TraceIds) };
        if (!key.PreservesBaseline(viewBefore) || key.CompareTo(selectedKey) < 0)
        {
            DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"Final collinear: view reject {DescribePlanKey(viewBefore)} -> {DescribePlanKey(key)}, selected axes retained");
            mergedRooms = selectedRooms;
            mergedPerimeter = selectedPerimeter;
            final = ForecastFixed(document, context, mergedPerimeter, mergedRooms);
            finalLayouts += final.FullLayouts;
            key = final.Key with { H = CountRetained(final.Facts), M = final.Key.M + CalculateTotalShift(chains, [.. mergedPerimeter, .. mergedRooms], context.Scoring.TraceIds) };
        }

        foreach (KeyValuePair<int, double> move in moved)
        {
            DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"#{move.Key} plan: axis {FormatNumber(move.Value)} mm");
        }

        string message = $"Placement: chains {chains.Count}, R0 {required.Count}, component whole view (independence unproved), global pairs {pairs.Count}, axes moved {moved.Count}; " +
            $"candidate states {result.Simulations} of {budget}, screens {result.Screens}, proven pruned {result.Pruned}; " +
            $"full layouts {simulator.LayoutEvaluations + finalLayouts}, reused {simulator.LayoutCacheHits}, search {FormatNumber(layoutTime.Elapsed.TotalMilliseconds)} ms; " +
            $"whole view {DescribePlanKey(viewBefore)} -> {DescribePlanKey(key)}, labels {final.Labels}, stop {result.Stop}; key time, ms: {simulator.Times}; " +
            $"text layouts: {LabelBatchLayout.TakeTotals()}";
        LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Information, nameof(DimensionPlan), message, null);
        context.TextLayout.SetForecastLayout(final.Layout, final.Facts);
        return (mergedRooms, mergedPerimeter, key, final.Labels, original, final.Conflicts);

        int CountRetained(ChainFact[] actual) => required.Count(PlanCoverage.CollectMeasuredPairs(actual).Contains);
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
            var data = new PlanEvaluation.Chain(fact, glyph, normal, rowPitchMm, sign == 0 ? 1 : sign, [fact.PerpMm], obstacles, index);
            var chain = new Chain(request.Source, data);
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

    private static (PlanKey Key, int Labels, ConflictReport Conflicts, ChainFact[] Facts, int FullLayouts, (LayoutLabel[] Labels, IReadOnlyList<LabelQuad>[] Obstacles, int[] TraceIds, LabelLayoutResult Result)? Layout) ForecastFixed(Document document, DimensionRunContext context, List<DimLine> perimeterLines, List<DimLine> roomLines)
    {
        List<Chain> chains = PrepareChains(context, perimeterLines, roomLines, candidates: false);
        var simulator = new PlanEvaluation(chains.Select(static chain => chain.Prepared).ToArray(), context.TextLayout.GetPreparation(document).Forecast) { CaptureLayout = true };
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

    private static List<DimLine> ApplyAxisShifts(List<DimLine> lines, Dictionary<int, double> moved) =>
        [.. lines.Select(line => moved.TryGetValue(line.TraceId, out double shiftMm)
            ? line with
            {
                PerpOffset = line.PerpOffset + UnitManager.MmToFoot(shiftMm),
                WallAxisGapMm = line.WallAxisGapMm == int.MaxValue ? int.MaxValue : line.WallAxisGapMm - (int)Math.Round(shiftMm),
            }
            : line)];

    private static XyBox BuildCandidateZone(Chain chain, double widthMm)
    {
        ChainFact fact = chain.Prepared.Fact;
        double depthMm = chain.Prepared.RowPitchMm;
        return PlanGroups.CreateZone(fact.Dx, fact.Dy, fact.AlongMinMm - widthMm, fact.AlongMaxMm + widthMm, chain.Prepared.AxesMm.Min() - depthMm, chain.Prepared.AxesMm.Max() + depthMm);
    }

    private static double[] BuildCandidateAxes(TextLayoutPreparation<ElementId> preparation, Chain chain)
    {
        double p0 = chain.Prepared.Fact.PerpMm;
        var axes = new List<double> { p0 };
        for (int k = 1; k <= DimensionThresholds.PlanAxisRows; k++)
        {
            double shiftMm = k * chain.Prepared.RowPitchMm;
            if (GetAxisRejectionReason(preparation, chain, shiftMm) is { } why)
            {
                DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"#{chain.Line.TraceId} plan axis +{k}: {why}");
                if (k == 1 && GetAxisRejectionReason(preparation, chain, shiftMm / 2) is null)
                {
                    axes.Add(p0 + chain.Prepared.Sign * shiftMm / 2);
                }
                break;
            }
            axes.Add(p0 + chain.Prepared.Sign * shiftMm);
        }
        return [.. axes];
    }

    private static string? GetAxisRejectionReason(TextLayoutPreparation<ElementId> preparation, Chain chain, double shiftMm)
    {
        ChainFact fact = chain.Prepared.Fact;
        DimLine line = chain.Line;
        double p0 = fact.PerpMm;
        int baseHits = CountAxisObstacleHits(chain, p0);
        ElementId? baseRoom = line.IsPerimeter ? null : preparation.FindRoomAt(GetAxisMidpoint(fact, p0));
        bool baseInRooms = baseRoom is not null && line.Rooms.Any(room => room.Id == baseRoom);
        double frontMinMm = DimensionThresholds.ResolveRoomOffsetMm(line.ShiftNormal.X, line.ShiftNormal.Y) + chain.Prepared.RowPitchMm / 2;

        if (Math.Abs(shiftMm) > 1000)
        {
            return "shift - beyond 1000 mm";
        }

        double p = p0 + (chain.Prepared.Sign * shiftMm);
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

        if (!line.IsPerimeter && line.WallAxisGapMm != int.MaxValue && line.WallAxisGapMm - shiftMm < frontMinMm)
        {
            return $"wall - gap {FormatNumber(line.WallAxisGapMm - shiftMm)} mm, need {FormatNumber(frontMinMm)} mm";
        }

        if (line.IsPerimeter && !PlanWallAxes.AreAllWallAxesWithinLimit(line.WallAxes ?? [], line.PerpOffset + UnitManager.MmToFoot(shiftMm)))
        {
            return "wall - beyond perimeter wall axes";
        }

        return baseInRooms && preparation.FindRoomAt(GetAxisMidpoint(fact, p)) is var room && !line.Rooms.Any(r => r.Id == room) ? "room" : null;
    }

    private static void AddTrackAxes(List<Chain> chains, DimLineContext context, TextLayoutPreparation<ElementId> preparation)
    {
        var origins = new Dictionary<int, double>();
        var bands = new Dictionary<(double Dx, double Dy, double Sign, long Wall), List<PlanTrack>>();
        for (int i = 0; i < chains.Count; i++)
        {
            Chain chain = chains[i];
            if (FindTrackOrigin(chain.Line, context) is not double origin)
            {
                continue;
            }
            double distance = UnitManager.FootToMm(chain.Line.PerpOffset - origin);
            int rows = Math.Max(1, chain.Line.TextPacking?.Rows ?? 1);
            double baseMm = CalculateTrackBase(chain.Line, distance);
            double desired = baseMm + rows * chain.Prepared.RowPitchMm;
            double height = UnitManager.FootToMm(chain.Prepared.Metrics.Height);
            double max = chain.Line.WallAxisGapMm == int.MaxValue ? distance + 1000 : Math.Min(distance + 1000, distance + chain.Line.WallAxisGapMm - height);
            var interval = new PlanTrack(i, chain.Prepared.Fact.AlongMinMm, chain.Prepared.Fact.AlongMaxMm, desired, chain.Prepared.RowPitchMm, rows, Math.Max(baseMm, distance - 1000), max);
            var key = (chain.Prepared.Fact.Dx, chain.Prepared.Fact.Dy, chain.Prepared.Sign, (long)Math.Round(UnitManager.FootToMm(origin)));
            if (!bands.TryGetValue(key, out List<PlanTrack>? band))
            {
                band = [];
                bands.Add(key, band);
            }
            band.Add(interval);
            origins[i] = distance;
            AddAxis(i, desired);
        }

        int proposed = 0;
        foreach (List<PlanTrack> band in bands.Values)
        {
            Dictionary<int, double> tracks = PlanTracks.Propose(band, (i, offset) => GetAxisRejectionReason(preparation, chains[i], offset - origins[i]) is null);
            foreach (KeyValuePair<int, double> track in tracks)
            {
                AddAxis(track.Key, track.Value);
                proposed++;
            }
        }
        DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"Initial tracks: bands {bands.Count}, proposed {proposed} of {origins.Count}; base 07 + required rows x pitch, shift cap 1000 mm");

        void AddAxis(int i, double offset)
        {
            Chain chain = chains[i];
            double shift = offset - origins[i];
            if (GetAxisRejectionReason(preparation, chain, shift) is not null)
            {
                return;
            }
            double axis = chain.Prepared.Fact.PerpMm + chain.Prepared.Sign * shift;
            if (!chain.Prepared.AxesMm.Any(value => Math.Abs(value - axis) < 1))
            {
                chains[i] = chain with { Prepared = chain.Prepared with { AxesMm = [.. chain.Prepared.AxesMm, axis] } };
            }
        }
    }

    private static double CalculateTrackBase(DimLine line, double distance)
    {
        if (line.IsPerimeter)
        {
            return DimensionThresholds.PerimeterOffsetMm;
        }
        int originalGap = line.WallAxisGapMm == int.MaxValue ? int.MaxValue : (int)Math.Round(distance + line.WallAxisGapMm);
        double iso = UnitManager.FootSqToMeterSq(line.Rooms.Max(static room => room.IsoperimetricAreaFtSq));
        double shape = line.Rooms.Max(room => DimensionThresholds.ResolveRoomOffsetShapeCorrectionMm(UnitManager.FootSqToMeterSq(room.IsoperimetricAreaFtSq), originalGap, room.ShapeComplexity));
        return DimensionThresholds.ResolveRoomOffsetMm(line.ShiftNormal.X, line.ShiftNormal.Y)
            + DimensionThresholds.ResolveRoomOffsetGapCorrectionMm(iso, originalGap) + shape
            + DimensionThresholds.ResolveRoomOffsetShortLineMm(UnitManager.FootToWholeMm(line.Length));
    }

    private static double? FindTrackOrigin(DimLine line, DimLineContext context)
    {
        double? nearest = null;
        foreach (Line chord in line.Chords)
        {
            if (GeometryUtils.VectorHelper.IsParallel(chord.Direction, line.Direction))
            {
                Consider(chord.GetEndPoint(0), chord.GetEndPoint(1));
            }
        }
        if (nearest is not null)
        {
            return nearest;
        }
        foreach (PlanWallAxes.Axis wall in line.BoundaryRawIds.SelectMany(id => context.Own[id]))
        {
            if (GeometryUtils.VectorHelper.IsParallel(wall.Direction, line.Direction))
            {
                Consider(wall.Start, wall.Start + wall.Direction * wall.Length);
            }
        }
        return nearest;

        void Consider(XYZ start, XYZ end)
        {
            double first = start.DotProduct(line.Direction), last = end.DotProduct(line.Direction);
            double perp = ((start + end) / 2).DotProduct(line.ShiftNormal);
            if (Math.Max(first, last) >= line.AlongMin && Math.Min(first, last) <= line.AlongMax && perp <= line.PerpOffset
                && (nearest is null || perp > nearest.Value))
            {
                nearest = perp;
            }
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


    internal static string DescribePlanKey(PlanKey key) => $"U{key.U} C{key.C} X{key.X} H{key.H} D{key.D} M{FormatNumber(key.M)}";

    private static string FormatNumber(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

}
