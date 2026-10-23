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

    private sealed record Chain(DimLine Line, DimensionType Type, ChainFact Fact, double RowPitchMm, double Sign, double[] AxesMm, LabelObstacles Obstacles, PlanXyIndex ObstacleIndex)
    {
        internal double CalculateShiftRows(int axis) => Math.Abs(AxesMm[axis] - AxesMm[0]) / RowPitchMm;

        internal double CalculateShiftMm(int axis) => Sign * (AxesMm[axis] - AxesMm[0]);

        internal ChainFact GetFactAtAxis(int axis) => Fact with
        {
            PerpMm = AxesMm[axis],
            FrontGapMm = Fact.FrontGapMm == int.MaxValue ? int.MaxValue : Fact.FrontGapMm - (int)Math.Round(CalculateShiftMm(axis)),
        };
    }

    internal static (List<DimLine> Rooms, List<DimLine> Perimeter, PlanKey Forecast, int Labels, ChainFact[] R0Chains, ConflictReport Conflicts) OptimizeLinePositions(
        Document document,
        DimensionTextLayoutSession session,
        List<DimLine> perimeterLines,
        List<DimLine> roomLines,
        IReadOnlyDictionary<int, PreparedDimensionReferences> prepared,
        PlanViewRun run)
    {
        (List<DimensionPlacementRequest> requests, ChainFact[] facts) = DimensionPlacement.PrepareRequestsAndFacts(session, perimeterLines, roomLines, prepared, run);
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

            var chain = new Chain(request.Source, request.Type, fact, rowPitchMm, sign == 0 ? 1 : sign, [], obstacles, index);
            chains.Add(chain with { AxesMm = BuildCandidateAxes(session, chain) });
        }

        var simulator = new Simulator(document, session, chains);
        XyBox[] zones = [.. chains.Select((_, i) => simulator.BuildCandidateZone(i))];
        int budget = DimensionThresholds.PlanMaxSimulations;
        var stops = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int simulations = 0, screens = 0;
        var moved = new Dictionary<int, double>();
        var layoutTime = new System.Diagnostics.Stopwatch();
        (int Queries, double Ms) roomsBefore = session.RoomCost;
        int pruned = 0, winnerRank = -1;
        int[][] components = PlanGroups.GroupOverlappingZones(zones);
        var pieces = components.SelectMany(group => PlanGroups.SplitLargeGroup(group, zones, DimensionThresholds.PlanMaxGroup)
            .Select(piece => (Piece: piece, Context: PlanGroups.FindNeighboringChains(piece, zones, group)))).ToList();
        foreach ((int[] group, int[] context) in pieces)
        {
            PlanChain[] planChains = [.. group.Select(i => new PlanChain(chains[i].Line.TraceId, chains[i].AxesMm, chains[i].RowPitchMm))];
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
                    double shiftMm = chain.CalculateShiftMm(result.Choice[j]);
                    moved[chain.Line.TraceId] = shiftMm;
                    DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"#{chain.Line.TraceId} plan: ось +{FormatNumber(chain.CalculateShiftRows(result.Choice[j]))} ряд(а) ({FormatNumber(shiftMm)} мм); группа {DescribePlanKey(result.Baseline)} → {DescribePlanKey(result.Key)}, stop={result.Stop}");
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
            if (!tried.Add((Math.Min(a, b), Math.Max(a, b))) || chains[a].AxesMm.Length * chains[b].AxesMm.Length < 2)
            {
                continue;
            }

            int[] pair = [a, b];
            int[] context = PlanGroups.FindNeighboringChains(pair, zones, all);
            PlanResult result = PlanSearch.FindBestPairPositions(
                new PlanChain(chains[a].Line.TraceId, chains[a].AxesMm, chains[a].RowPitchMm),
                new PlanChain(chains[b].Line.TraceId, chains[b].AxesMm, chains[b].RowPitchMm),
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
                DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"#{chains[a].Line.TraceId} plan pair: отказ по виду с #{chains[b].Line.TraceId}; группа {DescribePlanKey(result.Baseline)} → {DescribePlanKey(result.Key)}, вид {DescribePlanKey(viewCurrent)} → {DescribePlanKey(viewKey)}");
                continue;
            }

            viewCurrent = viewKey;
            IncrementStopCount(stops, "pair pair-gain");
            for (int j = 0; j < pair.Length; j++)
            {
                Chain chain = chains[pair[j]];
                simulator.Current[pair[j]] = result.Choice[j];
                double shiftMm = chain.CalculateShiftMm(result.Choice[j]);
                if (result.Choice[j] == 0)
                {
                    _ = moved.Remove(chain.Line.TraceId);
                }
                else
                {
                    moved[chain.Line.TraceId] = shiftMm;
                }

                DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"#{chain.Line.TraceId} plan pair: ось +{FormatNumber(chain.CalculateShiftRows(result.Choice[j]))} ряд(а) ({FormatNumber(shiftMm)} мм) с #{chains[pair[1 - j]].Line.TraceId}; группа {DescribePlanKey(result.Baseline)} → {DescribePlanKey(result.Key)}, вид → {DescribePlanKey(viewKey)}");
            }
        }

        PlanKey viewBefore = simulator.EvaluatePlan(all, new int[chains.Count], [], layout: true);
        PlanKey viewAfter = moved.Count == 0 ? viewBefore : simulator.EvaluatePlan(all, [.. simulator.Current], [], layout: true);
        string verdict = moved.Count == 0 ? "без изменений" : "принят";
        if (!viewAfter.PreservesBaseline(viewBefore))
        {
            verdict = "откат (plan-regress)";
            PlanMeasure[] lost = simulator.FindLostMeasures([.. simulator.Current]);
            string lostText = lost.Length == 0 ? string.Empty : $"; потеряно R0 {lost.Length}: {string.Join(", ", lost.Take(3))}";
            DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"plan-regress: весь вид {DescribePlanKey(viewBefore)} → {DescribePlanKey(viewAfter)}{lostText}, оси не меняются");
            moved.Clear();
            viewAfter = simulator.EvaluatePlan(all, new int[chains.Count], [], layout: true);
        }

        int[] sizes = [.. pieces.Select(static piece => piece.Piece.Length).OrderBy(static size => size)];
        string groups = sizes.Length == 0 ? "0" : $"{components.Length} → кусков {sizes.Length} (цепочек: медиана {sizes[sizes.Length / 2]}, макс {sizes[^1]}; соседей макс {pieces.Max(static piece => piece.Context.Length)})";
        string perLayout = simulations == 0 ? "—" : FormatNumber(layoutTime.Elapsed.TotalMilliseconds / simulations);
        (int Queries, double Ms) rooms = session.RoomCost;
        string message = $"План размещения: цепочек {chains.Count}, R0 {simulator.R0.Count}, групп {groups}, сдвинуто осей {moved.Count}, " +
            $"пробных раскладок {simulations} из {budget} (мс на раскладку {perLayout}), отсевов {screens}, из них без раскладки по X/H {pruned}, худшее место принятого хода в отсеве {winnerRank}; " +
            $"весь вид {DescribePlanKey(viewBefore)} → {DescribePlanKey(viewAfter)}, план {verdict}; " +
            "остановки: " + string.Join(", ", stops.Select(static stop => stop.Key + " " + stop.Value)) +
            $"; время ключа, мс: {simulator.Times}, помещения точки {rooms.Queries - roomsBefore.Queries} запросов {FormatNumber(rooms.Ms - roomsBefore.Ms)}";
        LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Information, nameof(DimensionPlan), message, null);
        foreach (string blocked in simulator.LastBlocked)
        {
            DimLineJournal.LogStageMessage(DimLineStyles.Planning, "plan не размещено: " + blocked);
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

    private static double[] BuildCandidateAxes(DimensionTextLayoutSession session, Chain chain)
    {
        ChainFact fact = chain.Fact;
        DimLine line = chain.Line;
        double p0 = fact.PerpMm;
        int baseHits = CountAxisObstacleHits(chain, p0);
        ElementId? baseRoom = line.IsPerimeter ? null : session.FindRoomAt(GetAxisMidpoint(fact, p0));
        bool baseInRooms = baseRoom is not null && line.Rooms.Any(room => room.Id == baseRoom);
        double frontMinMm = DimensionThresholds.ResolveRoomOffsetMm(line.ShiftNormal.X, line.ShiftNormal.Y) + (chain.RowPitchMm / 2);
        var axes = new List<double> { p0 };
        for (int k = 1; k <= DimensionThresholds.PlanAxisRows; k++)
        {
            double shiftMm = k * chain.RowPitchMm;
            if (GetAxisRejectionReason(shiftMm) is { } why)
            {
                DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"#{line.TraceId} plan axis +{k}: {why}");
                if (k == 1)
                {
                    // Полшага — когда целый ряд запрещён: те же проверки, подписи встают между рядами соседей.
                    string? half = GetAxisRejectionReason(shiftMm / 2);
                    DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"#{line.TraceId} plan axis +0.5: {half ?? "принята"}");
                    if (half is null)
                    {
                        axes.Add(p0 + (chain.Sign * shiftMm / 2));
                    }
                }

                break;
            }

            axes.Add(p0 + (chain.Sign * shiftMm));
        }

        return [.. axes];

        string? GetAxisRejectionReason(double shiftMm)
        {
            double p = p0 + (chain.Sign * shiftMm);
            foreach (WitnessFact witness in fact.Witnesses)
            {
                if (GetWitnessSide(witness, p) != GetWitnessSide(witness, p0))
                {
                    double edge = new[] { witness.PerpMinMm, witness.PerpMaxMm }.First(bound => (bound - p0) * (bound - p) <= 0);
                    double exitMm = Math.Abs(p - edge);
                    if (exitMm > DimensionThresholds.CrossesToleranceMm)
                    {
                        return $"crosses — грань {witness.HostId}@{FormatNumber(witness.AlongMm)}, выход {FormatNumber(exitMm)} мм";
                    }
                }
            }

            if (CountAxisObstacleHits(chain, p) is var hits && hits > baseHits)
            {
                return $"body — препятствий {hits} > {baseHits}";
            }

            if (!line.IsPerimeter && line.WallAxisGapMm != int.MaxValue && line.WallAxisGapMm - shiftMm < frontMinMm)
            {
                return $"wall — зазор {FormatNumber(line.WallAxisGapMm - shiftMm)} мм, нужно {FormatNumber(frontMinMm)} мм";
            }

            if (line.IsPerimeter && !PlanWallAxes.AreAllWallAxesWithinLimit(line.WallAxes ?? [], line.PerpOffset + UnitManager.MmToFoot(shiftMm)))
            {
                return "wall — за осями стен периметра";
            }

            return baseInRooms && session.FindRoomAt(GetAxisMidpoint(fact, p)) is var room && !line.Rooms.Any(r => r.Id == room) ? "room" : null;
        }
    }

    private static int GetWitnessSide(WitnessFact witness, double perpMm) => Math.Sign((perpMm - witness.PerpMinMm) * (perpMm - witness.PerpMaxMm));

    private static LabelPoint GetAxisMidpoint(ChainFact fact, double perpMm) =>
        GetPointAt(fact, (fact.AlongMinMm + fact.AlongMaxMm) / 2, perpMm);

    private static LabelPoint GetPointAt(ChainFact fact, double alongMm, double perpMm) =>
        (new LabelPoint(fact.Dx, fact.Dy) * UnitManager.MmToFoot(alongMm)) + (new LabelPoint(-fact.Dy, fact.Dx) * UnitManager.MmToFoot(perpMm));

    private static int CountAxisObstacleHits(Chain chain, double perpMm)
    {
        ChainFact fact = chain.Fact;
        double halfMm = (fact.LengthMm / 2) - BodyEndMarginMm;
        if (halfMm <= 0)
        {
            return 0;
        }

        var axis = new LabelQuad(GetAxisMidpoint(fact, perpMm), new LabelPoint(fact.Dx, fact.Dy), UnitManager.MmToFoot(halfMm), UnitManager.MmToFoot(BodyHalfThicknessMm));
        int hits = 0;
        chain.ObstacleIndex.Visit(axis.Bounds, k => hits += axis.Intersects(chain.Obstacles.Frames[k]) ? 1 : 0);
        return hits;
    }

    private static void IncrementStopCount(SortedDictionary<string, int> stops, string stop) => stops[stop] = stops.TryGetValue(stop, out int count) ? count + 1 : 1;

    internal static string DescribePlanKey(PlanKey key) => $"U{key.U} C{key.C} X{key.X} H{key.H} M{FormatNumber(key.M)}";

    private static string FormatNumber(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    private sealed class Simulator(Document document, DimensionTextLayoutSession session, IReadOnlyList<Chain> chains)
    {
        private readonly Dictionary<(int Chain, int Axis, string Keep), List<LayoutLabel>> _labels = [];
        private readonly Dictionary<IReadOnlyList<LabelQuad>, PlanXyIndex> _indexes = [];
        private readonly System.Diagnostics.Stopwatch _ledger = new(), _build = new(), _crossings = new(), _layout = new(), _conflicts = new();

        internal string Times => $"грани {FormatNumber(_ledger.Elapsed.TotalMilliseconds)}, подписи {FormatNumber(_build.Elapsed.TotalMilliseconds)}, " +
            $"пересечения {FormatNumber(_crossings.Elapsed.TotalMilliseconds)}, раскладка {FormatNumber(_layout.Elapsed.TotalMilliseconds)}, конфликты {FormatNumber(_conflicts.Elapsed.TotalMilliseconds)}";

        internal int[] Current { get; } = new int[chains.Count];

        internal int LastLabels { get; private set; }

        internal string[] LastBlocked { get; private set; } = [];

        internal (int Chain, int Blocker)[] LastBlockedPairs { get; private set; } = [];

        internal ConflictReport LastConflicts { get; private set; } = ConflictReport.Empty;

        private readonly (ChainFact[] Chains, HashSet<PlanMeasure> Measures) _r0 = BuildBaseline(chains);

        internal ChainFact[] R0Chains => _r0.Chains;

        internal HashSet<PlanMeasure> R0 => _r0.Measures;

        private static (ChainFact[] Chains, HashSet<PlanMeasure> Measures) BuildBaseline(IReadOnlyList<Chain> chains)
        {
            ChainFact[] kept = AssignReferences(chains, new int[chains.Count]).Kept;
            return (kept, PlanCoverage.CollectMeasuredPairs(kept));
        }

        internal PlanMeasure[] FindLostMeasures(int[] axes) => PlanCoverage.FindLostMeasures(R0, PlanCoverage.CollectMeasuredPairs(AssignReferences(chains, axes).Kept));

        private static (ChainFact[] Kept, bool[][] Keep, int[] Rank) AssignReferences(IReadOnlyList<Chain> chains, int[] axes)
        {
            ChainFact[] facts = [.. chains.Select((chain, i) => chain.GetFactAtAxis(axes[i]))];
            var ledger = new ReferenceLedger.Placement(facts);
            int[] rank = new int[chains.Count];
            for (int r = 0; r < ledger.Order.Length; r++)
            {
                rank[ledger.Order[r]] = r;
            }

            bool[][] keep = [.. Enumerable.Range(0, chains.Count).Select(ledger.GetExpectedReferences)];
            ChainFact[] kept = [.. facts.Select((fact, i) => fact with { Witnesses = [.. fact.Witnesses.Where((_, k) => keep[i][k])] })];
            return (kept, keep, rank);
        }

        internal XyBox BuildCandidateZone(int index)
        {
            Chain chain = chains[index];
            ChainFact fact = chain.Fact;
            double widthMm = GetLabelsAtAxis(index, 0, [.. fact.Witnesses.Select(static _ => true)]).Select(static label => UnitManager.FootToMm(label.Width)).DefaultIfEmpty().Max();
            double depthMm = chain.RowPitchMm;
            return PlanGroups.CreateZone(fact.Dx, fact.Dy, fact.AlongMinMm - widthMm, fact.AlongMaxMm + widthMm, chain.AxesMm.Min() - depthMm, chain.AxesMm.Max() + depthMm);
        }

        internal PlanKey EvaluatePlan(int[] group, int[] choice, int[] context, bool layout)
        {
            int[] axes = [.. Current];
            for (int j = 0; j < group.Length; j++)
            {
                axes[group[j]] = choice[j];
            }

            _ledger.Start();
            (ChainFact[] kept, bool[][] keep, int[] rank) = AssignReferences(chains, axes);
            HashSet<PlanMeasure> measures = PlanCoverage.CollectMeasuredPairs(kept);
            int coverage = R0.Count(measures.Contains);
            _ledger.Stop();

            _build.Start();
            var inGroup = new HashSet<int>(group);
            int[] members = [.. group.Concat(context).OrderBy(m => rank[m])];
            var labels = new List<LayoutLabel>();
            var obstacles = new List<IReadOnlyList<LabelQuad>>();
            var owners = new List<Chain>();
            var ownerIndex = new List<int>();
            double shift = group.Sum(g => chains[g].CalculateShiftRows(axes[g]));
            foreach (int m in members)
            {
                foreach (LayoutLabel label in GetLabelsAtAxis(m, axes[m], keep[m]))
                {
                    labels.Add(label with { Id = labels.Count, ChainId = rank[m] });
                    obstacles.Add(chains[m].Obstacles.Frames);
                    owners.Add(chains[m]);
                    ownerIndex.Add(m);
                }
            }

            _build.Stop();
            _crossings.Start();
            int crossings = 0;
            foreach (int a in members)
            {
                foreach (int b in members)
                {
                    crossings += a == b || (!inGroup.Contains(a) && !inGroup.Contains(b)) ? 0 : DimensionAnalysis.CountWitnessCrossings(kept[a], kept[b], DimensionAnalysis.IsParallel(kept[a], kept[b]));
                }
            }

            _crossings.Stop();
            _layout.Start();
            LabelCandidate[] snapshots = [.. labels.Select(LabelCandidates.CreateDefaultCandidate)];
            LabelCandidate[] final = snapshots;
            LabelCandidate?[] placements = [];
            IReadOnlyList<LabelTrace>? traces = null;
            int unresolved = 0;
            if (layout && labels.Count > 0)
            {
                LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(labels, obstacles, _indexes);
                unresolved = result.UnresolvedCount;
                final = LabelForecast.BuildCandidates(result.Plans, snapshots);
                placements = result.Placements;
                traces = result.Traces;
                if (group.Length == chains.Count)
                {
                    LastBlocked = DescribeBlockedLabels(result, ownerIndex, axes);
                }
                for (int i = 0; i < labels.Count && i < result.Placements.Length; i++)
                {
                    if (result.Placements[i] is { } placed)
                    {
                        shift += (placed.Position - snapshots[i].Position).Length / labels[i].RowPitch;
                    }
                }
            }

            _layout.Stop();
            LastLabels = labels.Count;
            _conflicts.Start();
            Func<int, LabelCandidate, int> hits = (i, candidate) => CountObstacleHits(owners[i], candidate.Frame);
            int conflicts;
            if (group.Length == chains.Count)
            {
                LastConflicts = LabelGeometry.BuildConflictReport(labels, snapshots, final, hits, i => owners[i].Line.TraceId, i => i < placements.Length && placements[i] is not null, i => owners[i].Obstacles.Entries, traces);
                conflicts = LastConflicts.Pairs.Length;
            }
            else
            {
                conflicts = LabelGeometry.CountConflicts(final, hits);
            }

            _conflicts.Stop();
            return new PlanKey(unresolved, conflicts, coverage, crossings, M: shift);
        }

        // Блокеры — по первым LabelTrace.MaxRejected отказам каждой подписи.
        private string[] DescribeBlockedLabels(LabelLayoutResult result, List<int> owner, int[] axes)
        {
            var byChain = new Dictionary<int, (int Count, SortedSet<int> Blockers)>();
            for (int i = 0; i < result.Placements.Length && result.Traces is { } traces; i++)
            {
                if (result.Placements[i] is not null)
                {
                    continue;
                }

                int chain = owner[i];
                (int count, SortedSet<int> blockers) = byChain.TryGetValue(chain, out var entry) ? entry : (0, []);
                foreach ((_, int blocker) in traces[i].Rejected)
                {
                    if (blocker >= 0 && owner[blocker] != chain)
                    {
                        _ = blockers.Add(owner[blocker]);
                    }
                }

                byChain[chain] = (count + 1, blockers);
            }

            LastBlockedPairs = [.. byChain.SelectMany(static item => item.Value.Blockers.Select(blocker => (Chain: item.Key, Blocker: blocker)))];

            return [.. byChain.OrderByDescending(static item => item.Value.Count).ThenBy(item => chains[item.Key].Line.TraceId)
                .Select(item => $"{DescribeChainAxis(item.Key)} подписей {item.Value.Count} ← {(item.Value.Blockers.Count == 0 ? "—" : string.Join(", ", item.Value.Blockers.Select(DescribeChainAxis)))}")];

            string DescribeChainAxis(int chain) => $"#{chains[chain].Line.TraceId} (ось +{FormatNumber(chains[chain].CalculateShiftRows(axes[chain]))} из +{FormatNumber(chains[chain].CalculateShiftRows(chains[chain].AxesMm.Length - 1))})";
        }

        private static int CountObstacleHits(Chain owner, LabelQuad frame)
        {
            var near = new List<LabelQuad>();
            owner.ObstacleIndex.Visit(frame.Bounds, k => near.Add(owner.Obstacles.Frames[k]));
            return LabelGeometry.CountObstacleHits(frame, near);
        }

        private List<LayoutLabel> GetLabelsAtAxis(int chain, int axis, bool[] keep)
        {
            string mask = new([.. keep.Select(static kept => kept ? '1' : '0')]);
            if (!_labels.TryGetValue((chain, axis, mask), out List<LayoutLabel>? labels))
            {
                Chain item = chains[chain];
                ChainFact fact = item.GetFactAtAxis(axis) with { Witnesses = [.. item.Fact.Witnesses.Where((_, k) => keep[k])] };
                labels = fact.Witnesses.Count < 2 ? [] : session.ForecastLabels(document, fact, item.Type, item.Line.ShiftNormal, 0, 0);
                _labels.Add((chain, axis, mask), labels);
            }

            return labels;
        }
    }
}
