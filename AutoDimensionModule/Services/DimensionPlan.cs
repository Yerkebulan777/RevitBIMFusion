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

    // Ось, ушедшая за край элемента грани не дальше допуска, выносную линию почти не меняет.
    private const double CrossesToleranceMm = 60;

    private const int TrialMoves = int.MaxValue;

    private sealed record Chain(int Request, DimLine Line, DimensionType Type, ChainFact Fact, double RowPitchMm, double Sign, double[] AxesMm, LabelObstacles Obstacles, PlanXyIndex ObstacleIndex)
    {
        internal double Shift(int axis) => Math.Abs(AxesMm[axis] - AxesMm[0]) / RowPitchMm;

        internal double ShiftMm(int axis) => Sign * (AxesMm[axis] - AxesMm[0]);

        internal ChainFact At(int axis) => Fact with
        {
            PerpMm = AxesMm[axis],
            FrontGapMm = Fact.FrontGapMm == int.MaxValue ? int.MaxValue : Fact.FrontGapMm - (int)Math.Round(ShiftMm(axis)),
        };
    }

    internal static (List<DimLine> Rooms, List<DimLine> Perimeter, PlanKey Forecast, int Labels, ChainFact[] R0Chains, ConflictReport Conflicts) Run(
        Document document,
        DimensionTextLayoutSession session,
        List<DimLine> perimeterLines,
        List<DimLine> roomLines,
        IReadOnlyDictionary<int, PreparedDimensionReferences> prepared,
        PlanViewRun run)
    {
        (List<DimensionPlacementRequest> requests, ChainFact[] facts) = DimensionPlacement.Prepare(session, perimeterLines, roomLines, prepared, run);
        var indexes = new Dictionary<LabelObstacles, PlanXyIndex>();
        List<Chain> chains = [];
        for (int i = 0; i < requests.Count; i++)
        {
            DimensionPlacementRequest request = requests[i];
            ChainFact fact = facts[i] with { TraceId = request.Source.TraceId };
            LabelMetrics glyph = session.Metrics.Get(request.Type);
            double rowPitchMm = UnitManager.FootToMm(LabelLayoutConfig.DefaultRowPitch(glyph.Height));
            double sign = Math.Sign(request.Source.ShiftNormal.X * -fact.Dy + request.Source.ShiftNormal.Y * fact.Dx);
            LabelObstacles obstacles = session.ObstaclesAlong(new XYZ(fact.Dx, fact.Dy, 0));
            if (!indexes.TryGetValue(obstacles, out PlanXyIndex? index))
            {
                index = new PlanXyIndex(ObstacleCellFt);
                for (int k = 0; k < obstacles.Frames.Count; k++)
                {
                    index.Add(k, obstacles.Frames[k].Bounds);
                }

                indexes.Add(obstacles, index);
            }

            var chain = new Chain(i, request.Source, request.Type, fact, rowPitchMm, sign == 0 ? 1 : sign, [], obstacles, index);
            chains.Add(chain with { AxesMm = Axes(session, chain) });
        }

        var simulator = new Simulator(document, session, chains);
        XyBox[] zones = [.. chains.Select((_, i) => simulator.Zone(i))];
        int budget = DimensionThresholds.PlanMaxSimulations;
        var stops = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int simulations = 0, screens = 0;
        var moved = new Dictionary<int, double>();
        var layoutTime = new System.Diagnostics.Stopwatch();
        (int Queries, double Ms) roomsBefore = session.RoomCost;
        int pruned = 0, winnerRank = -1;
        int[][] components = PlanGroups.Build(zones);
        var pieces = components.SelectMany(group => PlanGroups.Split(group, zones, DimensionThresholds.PlanMaxGroup)
            .Select(piece => (Piece: piece, Context: PlanGroups.Context(piece, zones, group)))).ToList();
        foreach ((int[] group, int[] context) in pieces)
        {
            PlanChain[] planChains = [.. group.Select(i => new PlanChain(chains[i].Line.TraceId, chains[i].AxesMm, chains[i].RowPitchMm))];
            (int, int)[] pairs = [.. group.SelectMany((a, ia) => group.Skip(ia + 1).Select((b, ib) => (ia, B: ia + 1 + ib, Overlap: zones[a].Overlaps(zones[b])))).Where(static pair => pair.Overlap).Select(static pair => (pair.ia, pair.B))];
            PlanResult result = PlanSearch.Run(
                planChains,
                pairs,
                choice =>
                {
                    layoutTime.Start();
                    PlanKey key = simulator.Key(group, choice, context, layout: true);
                    layoutTime.Stop();
                    return key;
                },
                choice => simulator.Key(group, choice, context, layout: false),
                Math.Max(0, budget - simulations),
                DimensionThresholds.PlanMaxPasses,
                TrialMoves);
            simulations += result.Simulations;
            screens += result.Screens;
            pruned += result.Pruned;
            winnerRank = Math.Max(winnerRank, result.WinnerRank);
            Count(stops, result.Stop);
            for (int j = 0; j < group.Length; j++)
            {
                Chain chain = chains[group[j]];
                simulator.Current[group[j]] = result.Choice[j];
                if (result.Choice[j] != 0)
                {
                    double shiftMm = chain.ShiftMm(result.Choice[j]);
                    moved[chain.Line.TraceId] = shiftMm;
                    DimLineJournal.Note(DimLineJournal.Dimensions, $"#{chain.Line.TraceId} plan: ось +{Format(chain.Shift(result.Choice[j]))} ряд(а) ({Format(shiftMm)} мм); группа {Describe(result.Baseline)} → {Describe(result.Key)}, stop={result.Stop}");
                }
            }
        }

        int[] all = [.. Enumerable.Range(0, chains.Count)];
        // Пары «цепочка с неразмещённой подписью — блокер»: все сочетания осей, которых нет среди ходов основного поиска.
        PlanKey viewCurrent = simulator.Key(all, [.. simulator.Current], [], layout: true);
        (int Chain, int Blocker)[] blockedPairs = simulator.LastBlockedPairs;
        var tried = new HashSet<(int, int)>();
        foreach ((int a, int b) in blockedPairs)
        {
            if (!tried.Add((Math.Min(a, b), Math.Max(a, b))) || chains[a].AxesMm.Length * chains[b].AxesMm.Length < 2)
            {
                continue;
            }

            int[] pair = [a, b];
            int[] context = PlanGroups.Context(pair, zones, all);
            PlanResult result = PlanSearch.Pair(
                new PlanChain(chains[a].Line.TraceId, chains[a].AxesMm, chains[a].RowPitchMm),
                new PlanChain(chains[b].Line.TraceId, chains[b].AxesMm, chains[b].RowPitchMm),
                [simulator.Current[a], simulator.Current[b]],
                choice =>
                {
                    layoutTime.Start();
                    PlanKey key = simulator.Key(pair, choice, context, layout: true);
                    layoutTime.Stop();
                    return key;
                },
                Math.Max(0, budget - simulations));
            simulations += result.Simulations;
            if (result.Stop != "pair-gain")
            {
                Count(stops, "pair " + result.Stop);
                continue;
            }

            // Сдвиг пары меняет отбор граней и порядок раскладки и за пределами соседей — ход принимается по всему виду.
            int[] candidate = [.. simulator.Current];
            candidate[a] = result.Choice[0];
            candidate[b] = result.Choice[1];
            simulations++;
            PlanKey viewKey = simulator.Key(all, candidate, [], layout: true);
            if (!viewKey.Keeps(viewCurrent) || viewKey.CompareTo(viewCurrent) <= 0)
            {
                Count(stops, "pair view-reject");
                DimLineJournal.Note(DimLineJournal.Dimensions, $"#{chains[a].Line.TraceId} plan pair: отказ по виду с #{chains[b].Line.TraceId}; группа {Describe(result.Baseline)} → {Describe(result.Key)}, вид {Describe(viewCurrent)} → {Describe(viewKey)}");
                continue;
            }

            viewCurrent = viewKey;
            Count(stops, "pair pair-gain");
            for (int j = 0; j < pair.Length; j++)
            {
                Chain chain = chains[pair[j]];
                simulator.Current[pair[j]] = result.Choice[j];
                double shiftMm = chain.ShiftMm(result.Choice[j]);
                if (result.Choice[j] == 0)
                {
                    _ = moved.Remove(chain.Line.TraceId);
                }
                else
                {
                    moved[chain.Line.TraceId] = shiftMm;
                }

                DimLineJournal.Note(DimLineJournal.Dimensions, $"#{chain.Line.TraceId} plan pair: ось +{Format(chain.Shift(result.Choice[j]))} ряд(а) ({Format(shiftMm)} мм) с #{chains[pair[1 - j]].Line.TraceId}; группа {Describe(result.Baseline)} → {Describe(result.Key)}, вид → {Describe(viewKey)}");
            }
        }

        PlanKey viewBefore = simulator.Key(all, new int[chains.Count], [], layout: true);
        PlanKey viewAfter = moved.Count == 0 ? viewBefore : simulator.Key(all, [.. simulator.Current], [], layout: true);
        string verdict = moved.Count == 0 ? "без изменений" : "принят";
        if (!viewAfter.Keeps(viewBefore))
        {
            verdict = "откат (plan-regress)";
            PlanMeasure[] lost = simulator.Lost([.. simulator.Current]);
            string lostText = lost.Length == 0 ? string.Empty : $"; потеряно R0 {lost.Length}: {string.Join(", ", lost.Take(3))}";
            DimLineJournal.Note(DimLineJournal.Dimensions, $"plan-regress: весь вид {Describe(viewBefore)} → {Describe(viewAfter)}{lostText}, оси не меняются");
            moved.Clear();
            viewAfter = simulator.Key(all, new int[chains.Count], [], layout: true);
        }

        int[] sizes = [.. pieces.Select(static piece => piece.Piece.Length).OrderBy(static size => size)];
        string groups = sizes.Length == 0 ? "0" : $"{components.Length} → кусков {sizes.Length} (цепочек: медиана {sizes[sizes.Length / 2]}, макс {sizes[^1]}; соседей макс {pieces.Max(static piece => piece.Context.Length)})";
        string perLayout = simulations == 0 ? "—" : Format(layoutTime.Elapsed.TotalMilliseconds / simulations);
        (int Queries, double Ms) rooms = session.RoomCost;
        string message = $"План размещения: цепочек {chains.Count}, R0 {simulator.R0.Count}, групп {groups}, сдвинуто осей {moved.Count}, " +
            $"пробных раскладок {simulations} из {budget} (мс на раскладку {perLayout}), отсевов {screens}, из них без раскладки по X/H {pruned}, худшее место принятого хода в отсеве {winnerRank}; " +
            $"весь вид {Describe(viewBefore)} → {Describe(viewAfter)}, план {verdict}; " +
            "остановки: " + string.Join(", ", stops.Select(static stop => stop.Key + " " + stop.Value)) +
            $"; время ключа, мс: {simulator.Times}, помещения точки {rooms.Queries - roomsBefore.Queries} запросов {Format(rooms.Ms - roomsBefore.Ms)}";
        LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Information, nameof(DimensionPlan), message, null);
        foreach (string blocked in simulator.LastBlocked)
        {
            DimLineJournal.Note(DimLineJournal.Dimensions, "plan не размещено: " + blocked);
        }
        return (Apply(roomLines, moved), Apply(perimeterLines, moved), viewAfter, simulator.LastLabels, simulator.R0Chains, simulator.LastConflicts);
    }

    private static List<DimLine> Apply(List<DimLine> lines, Dictionary<int, double> moved) =>
        [.. lines.Select(line => moved.TryGetValue(line.TraceId, out double shiftMm)
            ? line with
            {
                PerpOffset = line.PerpOffset + UnitManager.MmToFoot(shiftMm),
                WallAxisGapMm = line.WallAxisGapMm == int.MaxValue ? int.MaxValue : line.WallAxisGapMm - (int)Math.Round(shiftMm),
            }
            : line)];

    private static double[] Axes(DimensionTextLayoutSession session, Chain chain)
    {
        ChainFact fact = chain.Fact;
        DimLine line = chain.Line;
        double p0 = fact.PerpMm;
        int baseHits = BodyHits(chain, p0);
        ElementId? baseRoom = line.IsPerimeter ? null : session.RoomOf(Middle(fact, p0));
        bool baseInRooms = baseRoom is not null && line.Rooms.Any(room => room.Id == baseRoom);
        double frontMinMm = DimensionThresholds.ResolveRoomOffsetMm(line.ShiftNormal.X, line.ShiftNormal.Y) + (chain.RowPitchMm / 2);
        var axes = new List<double> { p0 };
        for (int k = 1; k <= DimensionThresholds.PlanAxisRows; k++)
        {
            double shiftMm = k * chain.RowPitchMm;
            if (Reject(shiftMm) is { } why)
            {
                DimLineJournal.Note(DimLineJournal.Dimensions, $"#{line.TraceId} plan axis +{k}: {why}");
                if (k == 1)
                {
                    // Полшага — когда целый ряд запрещён: те же проверки, подписи встают между рядами соседей.
                    string? half = Reject(shiftMm / 2);
                    DimLineJournal.Note(DimLineJournal.Dimensions, $"#{line.TraceId} plan axis +0.5: {half ?? "принята"}");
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

        string? Reject(double shiftMm)
        {
            double p = p0 + (chain.Sign * shiftMm);
            foreach (WitnessFact witness in fact.Witnesses)
            {
                if (Side(witness, p) != Side(witness, p0))
                {
                    double edge = new[] { witness.PerpMinMm, witness.PerpMaxMm }.First(bound => (bound - p0) * (bound - p) <= 0);
                    double exitMm = Math.Abs(p - edge);
                    if (exitMm > CrossesToleranceMm)
                    {
                        return $"crosses — грань {witness.HostId}@{Format(witness.AlongMm)}, выход {Format(exitMm)} мм";
                    }
                }
            }

            if (BodyHits(chain, p) is var hits && hits > baseHits)
            {
                return $"body — препятствий {hits} > {baseHits}";
            }

            if (!line.IsPerimeter && line.WallAxisGapMm != int.MaxValue && line.WallAxisGapMm - shiftMm < frontMinMm)
            {
                return $"wall — зазор {Format(line.WallAxisGapMm - shiftMm)} мм, нужно {Format(frontMinMm)} мм";
            }

            if (line.IsPerimeter && !PlanWallAxes.WithinWallAxes(line.WallAxes ?? [], line.PerpOffset + UnitManager.MmToFoot(shiftMm)))
            {
                return "wall — за осями стен периметра";
            }

            return baseInRooms && session.RoomOf(Middle(fact, p)) is var room && !line.Rooms.Any(r => r.Id == room) ? "room" : null;
        }
    }

    private static int Side(WitnessFact witness, double perpMm) => Math.Sign((perpMm - witness.PerpMinMm) * (perpMm - witness.PerpMaxMm));

    private static LabelPoint Middle(ChainFact fact, double perpMm) =>
        Point(fact, (fact.AlongMinMm + fact.AlongMaxMm) / 2, perpMm);

    private static LabelPoint Point(ChainFact fact, double alongMm, double perpMm) =>
        (new LabelPoint(fact.Dx, fact.Dy) * UnitManager.MmToFoot(alongMm)) + (new LabelPoint(-fact.Dy, fact.Dx) * UnitManager.MmToFoot(perpMm));

    private static int BodyHits(Chain chain, double perpMm)
    {
        ChainFact fact = chain.Fact;
        double halfMm = (fact.LengthMm / 2) - BodyEndMarginMm;
        if (halfMm <= 0)
        {
            return 0;
        }

        var axis = new LabelQuad(Middle(fact, perpMm), new LabelPoint(fact.Dx, fact.Dy), UnitManager.MmToFoot(halfMm), UnitManager.MmToFoot(BodyHalfThicknessMm));
        int hits = 0;
        chain.ObstacleIndex.Visit(axis.Bounds, k => hits += axis.Intersects(chain.Obstacles.Frames[k]) ? 1 : 0);
        return hits;
    }

    private static void Count(SortedDictionary<string, int> stops, string stop) => stops[stop] = stops.TryGetValue(stop, out int count) ? count + 1 : 1;

    internal static string Describe(PlanKey key) => $"U{key.U} C{key.C} X{key.X} H{key.H} M{Format(key.M)}";

    private static string Format(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    private sealed class Simulator(Document document, DimensionTextLayoutSession session, IReadOnlyList<Chain> chains)
    {
        private readonly Dictionary<(int Chain, int Axis, string Keep), List<LayoutLabel>> _labels = [];
        private readonly Dictionary<IReadOnlyList<LabelQuad>, PlanXyIndex> _indexes = [];
        private readonly System.Diagnostics.Stopwatch _ledger = new(), _build = new(), _crossings = new(), _layout = new(), _conflicts = new();

        internal string Times => $"грани {Format(_ledger.Elapsed.TotalMilliseconds)}, подписи {Format(_build.Elapsed.TotalMilliseconds)}, " +
            $"пересечения {Format(_crossings.Elapsed.TotalMilliseconds)}, раскладка {Format(_layout.Elapsed.TotalMilliseconds)}, конфликты {Format(_conflicts.Elapsed.TotalMilliseconds)}";

        internal int[] Current { get; } = new int[chains.Count];

        internal int LastLabels { get; private set; }

        internal string[] LastBlocked { get; private set; } = [];

        internal (int Chain, int Blocker)[] LastBlockedPairs { get; private set; } = [];

        internal ConflictReport LastConflicts { get; private set; } = ConflictReport.Empty;

        private readonly (ChainFact[] Chains, HashSet<PlanMeasure> Measures) _r0 = Baseline(chains);

        internal ChainFact[] R0Chains => _r0.Chains;

        internal HashSet<PlanMeasure> R0 => _r0.Measures;

        private static (ChainFact[] Chains, HashSet<PlanMeasure> Measures) Baseline(IReadOnlyList<Chain> chains)
        {
            ChainFact[] kept = Assign(chains, new int[chains.Count]).Kept;
            return (kept, PlanCoverage.Measures(kept));
        }

        internal PlanMeasure[] Lost(int[] axes) => PlanCoverage.Lost(R0, PlanCoverage.Measures(Assign(chains, axes).Kept));

        private static (ChainFact[] Kept, bool[][] Keep, int[] Rank) Assign(IReadOnlyList<Chain> chains, int[] axes)
        {
            ChainFact[] facts = [.. chains.Select((chain, i) => chain.At(axes[i]))];
            var ledger = new ReferenceLedger.Placement(facts);
            int[] rank = new int[chains.Count];
            for (int r = 0; r < ledger.Order.Length; r++)
            {
                rank[ledger.Order[r]] = r;
            }

            bool[][] keep = [.. Enumerable.Range(0, chains.Count).Select(ledger.Expected)];
            ChainFact[] kept = [.. facts.Select((fact, i) => fact with { Witnesses = [.. fact.Witnesses.Where((_, k) => keep[i][k])] })];
            return (kept, keep, rank);
        }

        internal XyBox Zone(int index)
        {
            Chain chain = chains[index];
            ChainFact fact = chain.Fact;
            double widthMm = Labels(index, 0, [.. fact.Witnesses.Select(static _ => true)]).Select(static label => UnitManager.FootToMm(label.Width)).DefaultIfEmpty().Max();
            double depthMm = chain.RowPitchMm;
            return PlanGroups.Zone(fact.Dx, fact.Dy, fact.AlongMinMm - widthMm, fact.AlongMaxMm + widthMm, chain.AxesMm.Min() - depthMm, chain.AxesMm.Max() + depthMm);
        }

        internal PlanKey Key(int[] group, int[] choice, int[] context, bool layout)
        {
            int[] axes = [.. Current];
            for (int j = 0; j < group.Length; j++)
            {
                axes[group[j]] = choice[j];
            }

            _ledger.Start();
            (ChainFact[] kept, bool[][] keep, int[] rank) = Assign(chains, axes);
            HashSet<PlanMeasure> measures = PlanCoverage.Measures(kept);
            int coverage = R0.Count(measures.Contains);
            _ledger.Stop();

            _build.Start();
            var inGroup = new HashSet<int>(group);
            int[] members = [.. group.Concat(context).OrderBy(m => rank[m])];
            var labels = new List<LayoutLabel>();
            var obstacles = new List<IReadOnlyList<LabelQuad>>();
            var owners = new List<Chain>();
            var ownerIndex = new List<int>();
            double shift = group.Sum(g => chains[g].Shift(axes[g]));
            foreach (int m in members)
            {
                foreach (LayoutLabel label in Labels(m, axes[m], keep[m]))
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
                    crossings += a == b || (!inGroup.Contains(a) && !inGroup.Contains(b)) ? 0 : DimensionAnalysis.WitnessCrossings(kept[a], kept[b], DimensionAnalysis.IsParallel(kept[a], kept[b]));
                }
            }

            _crossings.Stop();
            _layout.Start();
            LabelCandidate[] snapshots = [.. labels.Select(LabelCandidates.Default)];
            LabelCandidate[] final = snapshots;
            LabelCandidate?[] placements = [];
            IReadOnlyList<LabelTrace>? traces = null;
            int unresolved = 0;
            if (layout && labels.Count > 0)
            {
                LabelLayoutResult result = LabelBatchLayout.Run(labels, obstacles, _indexes);
                unresolved = result.UnresolvedCount;
                final = LabelForecast.Candidates(result.Plans, snapshots);
                placements = result.Placements;
                traces = result.Traces;
                if (group.Length == chains.Count)
                {
                    LastBlocked = Blocked(result, ownerIndex, axes);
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
            Func<int, LabelCandidate, int> hits = (i, candidate) => ObstacleHits(owners[i], candidate.Frame);
            int conflicts;
            if (group.Length == chains.Count)
            {
                LastConflicts = LabelGeometry.Report(labels, snapshots, final, hits, i => owners[i].Line.TraceId, i => i < placements.Length && placements[i] is not null, i => owners[i].Obstacles.Entries, traces);
                conflicts = LastConflicts.Pairs.Length;
            }
            else
            {
                conflicts = LabelGeometry.ConflictCount(final, hits);
            }

            _conflicts.Stop();
            return new PlanKey(unresolved, conflicts, coverage, crossings, M: shift);
        }

        // Блокеры — по первым LabelTrace.MaxRejected отказам каждой подписи.
        private string[] Blocked(LabelLayoutResult result, List<int> owner, int[] axes)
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
                .Select(item => $"{Name(item.Key)} подписей {item.Value.Count} ← {(item.Value.Blockers.Count == 0 ? "—" : string.Join(", ", item.Value.Blockers.Select(Name)))}")];

            string Name(int chain) => $"#{chains[chain].Line.TraceId} (ось +{Format(chains[chain].Shift(axes[chain]))} из +{Format(chains[chain].Shift(chains[chain].AxesMm.Length - 1))})";
        }

        private static int ObstacleHits(Chain owner, LabelQuad frame)
        {
            var near = new List<LabelQuad>();
            owner.ObstacleIndex.Visit(frame.Bounds, k => near.Add(owner.Obstacles.Frames[k]));
            return LabelGeometry.ObstacleHits(frame, near);
        }

        private List<LayoutLabel> Labels(int chain, int axis, bool[] keep)
        {
            string mask = new([.. keep.Select(static kept => kept ? '1' : '0')]);
            if (!_labels.TryGetValue((chain, axis, mask), out List<LayoutLabel>? labels))
            {
                Chain item = chains[chain];
                ChainFact fact = item.At(axis) with { Witnesses = [.. item.Fact.Witnesses.Where((_, k) => keep[k])] };
                labels = fact.Witnesses.Count < 2 ? [] : session.ForecastLabels(document, fact, item.Type, item.Line.ShiftNormal, 0, 0);
                _labels.Add((chain, axis, mask), labels);
            }

            return labels;
        }
    }
}
