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

    internal static (List<DimLine> Rooms, List<DimLine> Perimeter, PlanKey Forecast, int Labels, ChainFact[] R0Chains, ConflictReport Conflicts) OptimizeLinePositions(
        Document document,
        DimensionTextLayoutSession session,
        List<DimLine> perimeterLines,
        List<DimLine> roomLines,
        IReadOnlyDictionary<int, PreparedDimensionReferences> prepared,
        PlanViewRun run)
    {
        (List<DimensionPlacementRequest> requests, ChainFact[] facts) = DimensionPlacement.PrepareRequestsAndFacts(session, perimeterLines, roomLines, prepared, run);
        TextLayoutPreparation<ElementId> preparation = session.GetPreparation(document);
        var indexes = new Dictionary<LabelObstacles, PlanXyIndex>();
        List<Chain> chains = [];
        for (int i = 0; i < requests.Count; i++)
        {
            DimensionPlacementRequest request = requests[i];
            ChainFact fact = facts[i] with { TraceId = request.Source.TraceId };
            LabelMetrics glyph = session.Metrics.GetForType(request.Type);
            double rowPitchMm = UnitManager.FootToMm(LabelLayoutConfig.CalculateDefaultRowPitch(glyph.Height));
            double sign = Math.Sign(request.Source.ShiftNormal.X * -fact.Dy + request.Source.ShiftNormal.Y * fact.Dx);
            LabelObstacles obstacles = session.GetObstaclesForDirection(new XYZ(fact.Dx, fact.Dy, 0));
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
            var data = new PlanEvaluation.Chain(fact, glyph, normal, rowPitchMm, sign == 0 ? 1 : sign, [], obstacles, index);
            var chain = new Chain(request.Source, data);
            double[] axes = BuildCandidateAxes(preparation, chain);
            chains.Add(chain with { Prepared = data with { AxesMm = axes } });
        }

        PlanEvaluation.Chain[] preparedChains = [.. chains.Select(static chain => chain.Prepared)];
        var simulator = new PlanEvaluation(preparedChains, preparation.Forecast);
        XyBox[] zones = [.. chains.Select((chain, i) => BuildCandidateZone(chain, simulator.GetMaximumLabelWidthMm(i)))];
        int budget = DimensionThresholds.PlanMaxSimulations;
        var stops = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int simulations = 0, screens = 0;
        var moved = new Dictionary<int, double>();
        var layoutTime = new System.Diagnostics.Stopwatch();
        (int Queries, double Ms) roomsBefore = (preparation.RoomQueries, preparation.RoomMs);
        int pruned = 0, winnerRank = -1;
        int[][] components = PlanGroups.GroupOverlappingZones(zones);
        var pieces = components.SelectMany(group => PlanGroups.SplitLargeGroup(group, zones, DimensionThresholds.PlanMaxGroup)
            .Select(piece => (Piece: piece, Context: PlanGroups.FindNeighboringChains(piece, zones, group)))).ToList();
        foreach ((int[] group, int[] context) in pieces)
        {
            PlanChain[] planChains = [.. group.Select(i => new PlanChain(chains[i].Line.TraceId, chains[i].Prepared.AxesMm, chains[i].Prepared.RowPitchMm))];
            (int, int)[] pairs = [.. group.SelectMany((a, ia) => group.Skip(ia + 1).Select((b, ib) => (ia, B: ia + 1 + ib, Overlap: zones[a].Overlaps(zones[b])))).Where(static pair => pair.Overlap).Select(static pair => (pair.ia, pair.B))];
            PlanResult result = PlanSearch.FindBestAxisPositions(
                planChains,
                pairs,
                choice =>
                {
                    layoutTime.Start();
                    PlanKey key = simulator.EvaluatePlan(group, choice, context, layout: true);
                    layoutTime.Stop();
                    return key;
                },
                choice => simulator.EvaluatePlan(group, choice, context, layout: false),
                Math.Max(0, budget - simulations),
                DimensionThresholds.PlanMaxPasses);
            simulations += result.Simulations;
            screens += result.Screens;
            pruned += result.Pruned;
            winnerRank = Math.Max(winnerRank, result.WinnerRank);
            IncrementStopCount(stops, result.Stop);
            for (int j = 0; j < group.Length; j++)
            {
                Chain chain = chains[group[j]];
                simulator.Current[group[j]] = result.Choice[j];
                if (result.Choice[j] != 0)
                {
                    double shiftMm = chain.Prepared.CalculateShiftMm(result.Choice[j]);
                    moved[chain.Line.TraceId] = shiftMm;
                    DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"#{chain.Line.TraceId} plan: axis +{FormatNumber(chain.Prepared.CalculateShiftRows(result.Choice[j]))} rows ({FormatNumber(shiftMm)} mm); group {DescribePlanKey(result.Baseline)} -> {DescribePlanKey(result.Key)}, stop={result.Stop}");
                }
            }
        }

        int[] all = [.. Enumerable.Range(0, chains.Count)];
        // Пары «цепочка с неразмещённой подписью — блокер»: все сочетания осей, которых нет среди ходов основного поиска.
        PlanKey viewCurrent = simulator.EvaluatePlan(all, [.. simulator.Current], [], layout: true);
        (int Chain, int Blocker)[] blockedPairs = simulator.LastBlockedPairs;
        var tried = new HashSet<(int, int)>();
        foreach ((int a, int b) in blockedPairs)
        {
            if (!tried.Add((Math.Min(a, b), Math.Max(a, b))) || chains[a].Prepared.AxesMm.Length * chains[b].Prepared.AxesMm.Length < 2)
            {
                continue;
            }

            int[] pair = [a, b];
            int[] context = PlanGroups.FindNeighboringChains(pair, zones, all);
            PlanResult result = PlanSearch.FindBestPairPositions(
                new PlanChain(chains[a].Line.TraceId, chains[a].Prepared.AxesMm, chains[a].Prepared.RowPitchMm),
                new PlanChain(chains[b].Line.TraceId, chains[b].Prepared.AxesMm, chains[b].Prepared.RowPitchMm),
                [simulator.Current[a], simulator.Current[b]],
                choice =>
                {
                    layoutTime.Start();
                    PlanKey key = simulator.EvaluatePlan(pair, choice, context, layout: true);
                    layoutTime.Stop();
                    return key;
                },
                Math.Max(0, budget - simulations));
            simulations += result.Simulations;
            if (result.Stop != "pair-gain")
            {
                IncrementStopCount(stops, "pair " + result.Stop);
                continue;
            }

            // Сдвиг пары меняет отбор граней и порядок раскладки и за пределами соседей — ход принимается по всему виду.
            int[] candidate = [.. simulator.Current];
            candidate[a] = result.Choice[0];
            candidate[b] = result.Choice[1];
            simulations++;
            PlanKey viewKey = simulator.EvaluatePlan(all, candidate, [], layout: true);
            if (!viewKey.PreservesBaseline(viewCurrent) || viewKey.CompareTo(viewCurrent) <= 0)
            {
                IncrementStopCount(stops, "pair view-reject");
                DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"#{chains[a].Line.TraceId} plan pair: view reject with #{chains[b].Line.TraceId}; group {DescribePlanKey(result.Baseline)} -> {DescribePlanKey(result.Key)}, view {DescribePlanKey(viewCurrent)} -> {DescribePlanKey(viewKey)}");
                continue;
            }

            viewCurrent = viewKey;
            IncrementStopCount(stops, "pair pair-gain");
            for (int j = 0; j < pair.Length; j++)
            {
                Chain chain = chains[pair[j]];
                simulator.Current[pair[j]] = result.Choice[j];
                double shiftMm = chain.Prepared.CalculateShiftMm(result.Choice[j]);
                if (result.Choice[j] == 0)
                {
                    _ = moved.Remove(chain.Line.TraceId);
                }
                else
                {
                    moved[chain.Line.TraceId] = shiftMm;
                }

                DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"#{chain.Line.TraceId} plan pair: axis +{FormatNumber(chain.Prepared.CalculateShiftRows(result.Choice[j]))} rows ({FormatNumber(shiftMm)} mm) with #{chains[pair[1 - j]].Line.TraceId}; group {DescribePlanKey(result.Baseline)} -> {DescribePlanKey(result.Key)}, view -> {DescribePlanKey(viewKey)}");
            }
        }

        PlanKey viewBefore = simulator.EvaluatePlan(all, new int[chains.Count], [], layout: true);
        PlanKey viewAfter = moved.Count == 0 ? viewBefore : simulator.EvaluatePlan(all, [.. simulator.Current], [], layout: true);
        string verdict = moved.Count == 0 ? "unchanged" : "accepted";
        if (!viewAfter.PreservesBaseline(viewBefore))
        {
            verdict = "rollback (plan-regress)";
            PlanMeasure[] lost = simulator.FindLostMeasures([.. simulator.Current]);
            string lostText = lost.Length == 0 ? string.Empty : $"; lost R0 {lost.Length}: {string.Join(", ", lost.Take(3))}";
            DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"plan-regress: whole view {DescribePlanKey(viewBefore)} -> {DescribePlanKey(viewAfter)}{lostText}, axes unchanged");
            moved.Clear();
            viewAfter = simulator.EvaluatePlan(all, new int[chains.Count], [], layout: true);
        }

        int[] sizes = [.. pieces.Select(static piece => piece.Piece.Length).OrderBy(static size => size)];
        string groups = sizes.Length == 0 ? "0" : $"{components.Length} -> {sizes.Length} pieces (chains: median {sizes[sizes.Length / 2]}, max {sizes[^1]}; neighbors max {pieces.Max(static piece => piece.Context.Length)})";
        string perLayout = simulations == 0 ? "none" : FormatNumber(layoutTime.Elapsed.TotalMilliseconds / simulations);
        (int Queries, double Ms) rooms = (preparation.RoomQueries, preparation.RoomMs);
        string message = $"Placement: chains {chains.Count}, R0 {simulator.R0.Count}, groups {groups}, axes moved {moved.Count}, " +
            $"trial layouts {simulations} of {budget} ({perLayout} ms per layout), screens {screens}, of them without X/H layout {pruned}, worst rank of accepted move in screens {winnerRank}; " +
            $"whole view {DescribePlanKey(viewBefore)} -> {DescribePlanKey(viewAfter)}, plan {verdict}; " +
            "stops: " + string.Join(", ", stops.Select(static stop => stop.Key + " " + stop.Value)) +
            $"; key time, ms: {simulator.Times}, room point queries {rooms.Queries - roomsBefore.Queries} in {FormatNumber(rooms.Ms - roomsBefore.Ms)} ms";
        LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Information, nameof(DimensionPlan), message, null);
        foreach (string blocked in simulator.LastBlocked)
        {
            DimLineJournal.LogStageMessage(DimLineStyles.Planning, "not placed: " + blocked);
        }
        return (ApplyAxisShifts(roomLines, moved), ApplyAxisShifts(perimeterLines, moved), viewAfter, simulator.LastLabels, simulator.R0Chains, simulator.LastConflicts);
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
        ChainFact fact = chain.Prepared.Fact;
        DimLine line = chain.Line;
        double p0 = fact.PerpMm;
        int baseHits = CountAxisObstacleHits(chain, p0);
        ElementId? baseRoom = line.IsPerimeter ? null : preparation.FindRoomAt(GetAxisMidpoint(fact, p0));
        bool baseInRooms = baseRoom is not null && line.Rooms.Any(room => room.Id == baseRoom);
        double frontMinMm = DimensionThresholds.ResolveRoomOffsetMm(line.ShiftNormal.X, line.ShiftNormal.Y) + (chain.Prepared.RowPitchMm / 2);
        var axes = new List<double> { p0 };
        for (int k = 1; k <= DimensionThresholds.PlanAxisRows; k++)
        {
            double shiftMm = k * chain.Prepared.RowPitchMm;
            if (GetAxisRejectionReason(shiftMm) is { } why)
            {
                DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"#{line.TraceId} plan axis +{k}: {why}");
                if (k == 1)
                {
                    // Полшага — когда целый ряд запрещён: те же проверки, подписи встают между рядами соседей.
                    string? half = GetAxisRejectionReason(shiftMm / 2);
                    DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"#{line.TraceId} plan axis +0.5: {half ?? "accepted"}");
                    if (half is null)
                    {
                        axes.Add(p0 + (chain.Prepared.Sign * shiftMm / 2));
                    }
                }

                break;
            }

            axes.Add(p0 + (chain.Prepared.Sign * shiftMm));
        }

        return [.. axes];

        string? GetAxisRejectionReason(double shiftMm)
        {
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

    private static void IncrementStopCount(SortedDictionary<string, int> stops, string stop) => stops[stop] = stops.TryGetValue(stop, out int count) ? count + 1 : 1;

    internal static string DescribePlanKey(PlanKey key) => $"U{key.U} C{key.C} X{key.X} H{key.H} M{FormatNumber(key.M)}";

    private static string FormatNumber(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

}
