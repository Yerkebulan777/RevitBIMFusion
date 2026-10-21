using System.Globalization;
using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// План размещения осей перед 13 (флаг PlanningEnabled, Docs/AutoDimension-Planning.md): только PerpOffset и WallAxisGapMm линий.
// Ось двигается от своей стены на целые шаги ряда; поиск — PlanSearch по группам, симуляция — LabelBatchLayout группы.
internal static class DimensionPlan
{
    // Отрезок оси для проверки тела: торцы касаются граней — не считаются.
    private const double BodyEndMarginMm = 50;
    private const double BodyHalfThicknessMm = 1;
    private const double ObstacleCellFt = 5;

    // Правильность важнее скорости: пробную раскладку получает каждый ход, отсев без раскладки только упорядочивает их.
    private const int TrialMoves = int.MaxValue;

    private sealed record Chain(int Request, DimLine Line, DimensionType Type, ChainFact Fact, double RowPitchMm, double Sign, double[] AxesMm, LabelObstacles Obstacles, PlanXyIndex ObstacleIndex)
    {
        internal int Shift(int axis) => (int)Math.Round(Math.Abs(AxesMm[axis] - AxesMm[0]) / RowPitchMm);
    }

    // Forecast — ключ прогноза всего вида на итоговых осях, Labels — число подписей прогноза: после Solve сверяются с фактом.
    internal static (List<DimLine> Rooms, List<DimLine> Perimeter, PlanKey Forecast, int Labels) Run(
        Document document,
        DimensionTextLayoutSession session,
        List<DimLine> perimeterLines,
        List<DimLine> roomLines,
        IReadOnlyDictionary<int, PreparedDimensionReferences> prepared,
        PlanViewRun run)
    {
        (List<DimensionPlacementRequest> requests, ChainFact[] facts) = DimensionPlacement.Prepare(session, perimeterLines, roomLines, prepared, run);
        var indexes = new Dictionary<LabelObstacles, PlanXyIndex>();
        // Цепочка — каждый запрос, индекс цепочки = индекс запроса: общие грани ReferenceLedger делит между всеми.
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
        // Связную группу крупнее PlanMaxGroup режем на куски; соседи куска раскладываются на уже выбранных осях.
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
                    double shiftMm = chain.Sign * (chain.AxesMm[result.Choice[j]] - chain.AxesMm[0]);
                    moved[chain.Line.TraceId] = shiftMm;
                    DimLineJournal.Note(DimLineJournal.Dimensions, $"#{chain.Line.TraceId} plan: ось +{chain.Shift(result.Choice[j])} ряд(а) ({Format(shiftMm)} мм); группа {Describe(result.Baseline)} → {Describe(result.Key)}, stop={result.Stop}");
                }
            }
        }

        // Куски искались с соседями, но не со всем видом: итог проверяется раскладкой всего вида. Хуже baseline по U, C или X — откат.
        int[] all = [.. Enumerable.Range(0, chains.Count)];
        PlanKey viewBefore = simulator.Key(all, new int[chains.Count], [], layout: true);
        PlanKey viewAfter = moved.Count == 0 ? viewBefore : simulator.Key(all, [.. simulator.Current], [], layout: true);
        string verdict = moved.Count == 0 ? "без изменений" : "принят";
        if (!viewAfter.Keeps(viewBefore))
        {
            verdict = "откат (plan-regress)";
            DimLineJournal.Note(DimLineJournal.Dimensions, $"plan-regress: весь вид {Describe(viewBefore)} → {Describe(viewAfter)}, оси не меняются");
            moved.Clear();
            viewAfter = viewBefore;
        }

        int[] sizes = [.. pieces.Select(static piece => piece.Piece.Length).OrderBy(static size => size)];
        string groups = sizes.Length == 0 ? "0" : $"{components.Length} → кусков {sizes.Length} (цепочек: медиана {sizes[sizes.Length / 2]}, макс {sizes[^1]}; соседей макс {pieces.Max(static piece => piece.Context.Length)})";
        string perLayout = simulations == 0 ? "—" : Format(layoutTime.Elapsed.TotalMilliseconds / simulations);
        (int Queries, double Ms) rooms = session.RoomCost;
        string message = $"План размещения: цепочек {chains.Count}, групп {groups}, сдвинуто осей {moved.Count}, " +
            $"пробных раскладок {simulations} из {budget} (мс на раскладку {perLayout}), отсевов {screens}, из них без раскладки по X/H {pruned}, худшее место принятого хода в отсеве {winnerRank}; " +
            $"весь вид {Describe(viewBefore)} → {Describe(viewAfter)}, план {verdict}; " +
            "остановки: " + string.Join(", ", stops.Select(static stop => stop.Key + " " + stop.Value)) +
            $"; время ключа, мс: {simulator.Times}, помещения точки {rooms.Queries - roomsBefore.Queries} запросов {Format(rooms.Ms - roomsBefore.Ms)}";
        LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Information, nameof(DimensionPlan), message, null);
        int forecastLabels = simulator.LastLabels;
        if (moved.Count == 0)
        {
            _ = simulator.Key(all, new int[chains.Count], [], layout: false);
            forecastLabels = simulator.LastLabels;
        }

        return (Apply(roomLines, moved), Apply(perimeterLines, moved), viewAfter, forecastLabels);
    }

    // Сдвиг вдоль ShiftNormal на (p − p0)·знак мм: от своей стены; зазор до стены впереди уменьшается на столько же.
    private static List<DimLine> Apply(List<DimLine> lines, Dictionary<int, double> moved) =>
        [.. lines.Select(line => moved.TryGetValue(line.TraceId, out double shiftMm)
            ? line with
            {
                PerpOffset = line.PerpOffset + UnitManager.MmToFoot(shiftMm),
                WallAxisGapMm = line.WallAxisGapMm == int.MaxValue ? int.MaxValue : line.WallAxisGapMm - (int)Math.Round(shiftMm),
            }
            : line)];

    // Оси p0 + k·r от своей стены, k = 0…PlanAxisRows (раздел 4 Planning). Индекс 0 — baseline.
    private static double[] Axes(DimensionTextLayoutSession session, Chain chain)
    {
        ChainFact fact = chain.Fact;
        DimLine line = chain.Line;
        double p0 = fact.PerpMm;
        int baseHits = BodyHits(chain, p0);
        ElementId? baseRoom = line.IsPerimeter ? null : session.RoomOf(Middle(fact, p0));
        bool baseInRooms = baseRoom is not null && line.Rooms.Any(room => room.Id == baseRoom);
        double frontMinMm = DimensionThresholds.ResolveRoomOffsetMm(line.ShiftNormal.X, line.ShiftNormal.Y) + chain.RowPitchMm;
        var axes = new List<double> { p0 };
        for (int k = 1; k <= DimensionThresholds.PlanAxisRows; k++)
        {
            double shiftMm = k * chain.RowPitchMm;
            double p = p0 + (chain.Sign * shiftMm);
            string? why =
                fact.Witnesses.Any(witness => Side(witness, p) != Side(witness, p0)) ? "crosses"
                : BodyHits(chain, p) > baseHits ? "body"
                : !line.IsPerimeter && line.WallAxisGapMm != int.MaxValue && line.WallAxisGapMm - shiftMm < frontMinMm ? "wall"
                : line.IsPerimeter && !PlanWallAxes.WithinWallAxes(line.WallAxes ?? [], line.PerpOffset + UnitManager.MmToFoot(shiftMm)) ? "wall"
                : baseInRooms && session.RoomOf(Middle(fact, p)) is var room && !line.Rooms.Any(r => r.Id == room) ? "room"
                : null;
            if (why is not null)
            {
                DimLineJournal.Note(DimLineJournal.Dimensions, $"#{line.TraceId} plan axis +{k}: {why}");
                break;
            }

            axes.Add(p);
        }

        return [.. axes];
    }

    // Знак грани относительно оси: смена — выносная станет пересекать линию или перестанет.
    private static int Side(WitnessFact witness, double perpMm) => Math.Sign((perpMm - witness.PerpMinMm) * (perpMm - witness.PerpMaxMm));

    private static LabelPoint Middle(ChainFact fact, double perpMm) =>
        Point(fact, (fact.AlongMinMm + fact.AlongMaxMm) / 2, perpMm);

    private static LabelPoint Point(ChainFact fact, double alongMm, double perpMm) =>
        (new LabelPoint(fact.Dx, fact.Dy) * UnitManager.MmToFoot(alongMm)) + (new LabelPoint(-fact.Dy, fact.Dx) * UnitManager.MmToFoot(perpMm));

    // Стены, колонны и сохранённый текст, которые пересекает отрезок оси без торцов.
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

    // Ключ варианта группы. layout: false — отсев: рамки в штатной позиции, U не считается.
    // Как в настоящем прогоне: общие грани заново делит ReferenceLedger на осях варианта (сосед по AdjacentPerpMm зависит от оси),
    // подписи идут в порядке создания размеров (Placement.Order) — раскладка от порядка зависит.
    private sealed class Simulator(Document document, DimensionTextLayoutSession session, IReadOnlyList<Chain> chains)
    {
        private readonly Dictionary<(int Chain, int Axis, string Keep), List<LayoutLabel>> _labels = [];
        private readonly Dictionary<IReadOnlyList<LabelQuad>, PlanXyIndex> _indexes = [];
        private readonly System.Diagnostics.Stopwatch _ledger = new(), _build = new(), _crossings = new(), _layout = new(), _conflicts = new();

        // Доли ключа по всем вызовам (раскладка и отсев): где тратится время пробы.
        internal string Times => $"грани {Format(_ledger.Elapsed.TotalMilliseconds)}, подписи {Format(_build.Elapsed.TotalMilliseconds)}, " +
            $"пересечения {Format(_crossings.Elapsed.TotalMilliseconds)}, раскладка {Format(_layout.Elapsed.TotalMilliseconds)}, конфликты {Format(_conflicts.Elapsed.TotalMilliseconds)}";

        // Выбранная ось каждой цепочки (индекс в AxesMm): соседи куска и остальной вид — на ней.
        internal int[] Current { get; } = new int[chains.Count];

        // Подписей в последнем варианте.
        internal int LastLabels { get; private set; }

        // Зона влияния: вдоль ± самая широкая подпись, поперёк — оси-кандидаты ± один ряд.
        // (MaxRows + 1) рядов раздела 6 связывали весь план в одну группу; дальние подписи учитывает раскладка соседей.
        internal XyBox Zone(int index)
        {
            Chain chain = chains[index];
            ChainFact fact = chain.Fact;
            double widthMm = Labels(index, 0, [.. fact.Witnesses.Select(static _ => true)]).Select(static label => UnitManager.FootToMm(label.Width)).DefaultIfEmpty().Max();
            double depthMm = chain.RowPitchMm;
            return PlanGroups.Zone(fact.Dx, fact.Dy, fact.AlongMinMm - widthMm, fact.AlongMaxMm + widthMm, chain.AxesMm.Min() - depthMm, chain.AxesMm.Max() + depthMm);
        }

        // Соседи context — на Current, в ключ входят их подписи и выносные; X — пары, где есть цепочка куска.
        // H — охват: различные грани (элемент, положение вдоль, ось H/V), оставшиеся хоть у одной цепочки вида.
        internal PlanKey Key(int[] group, int[] choice, int[] context, bool layout)
        {
            int[] axes = [.. Current];
            for (int j = 0; j < group.Length; j++)
            {
                axes[group[j]] = choice[j];
            }

            _ledger.Start();
            ChainFact[] facts = [.. chains.Select((chain, i) => chain.Fact with { PerpMm = chain.AxesMm[axes[i]] })];
            var ledger = new ReferenceLedger.Placement(facts);
            int[] rank = new int[chains.Count];
            for (int r = 0; r < ledger.Order.Length; r++)
            {
                rank[ledger.Order[r]] = r;
            }

            bool[][] keep = [.. ledger.Owners.Select(static row => row.Select(static owner => owner is null).ToArray())];
            ChainFact[] kept = [.. facts.Select((fact, i) => fact with { Witnesses = [.. fact.Witnesses.Where((_, k) => keep[i][k])] })];
            int coverage = kept.SelectMany(static fact => fact.Witnesses.Select(witness =>
                (witness.HostId, Math.Round(witness.AlongMm), Math.Abs(fact.Dx) >= Math.Abs(fact.Dy)))).Distinct().Count();
            _ledger.Stop();

            _build.Start();
            var inGroup = new HashSet<int>(group);
            int[] members = [.. group.Concat(context).OrderBy(m => rank[m])];
            var labels = new List<LayoutLabel>();
            var obstacles = new List<IReadOnlyList<LabelQuad>>();
            var owners = new List<Chain>();
            double shift = group.Sum(g => chains[g].Shift(axes[g]));
            foreach (int m in members)
            {
                foreach (LayoutLabel label in Labels(m, axes[m], keep[m]))
                {
                    labels.Add(label with { Id = labels.Count, ChainId = rank[m] });
                    obstacles.Add(chains[m].Obstacles.Frames);
                    owners.Add(chains[m]);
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
            LabelQuad[] frames = [.. snapshots.Select(static snapshot => snapshot.Frame)];
            int unresolved = 0;
            if (layout && labels.Count > 0)
            {
                LabelLayoutResult result = LabelBatchLayout.Run(labels, obstacles, _indexes);
                unresolved = result.UnresolvedCount;
                frames = LabelForecast.Frames(result.Plans, snapshots);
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
            int conflicts = Conflicts(frames, owners);
            _conflicts.Stop();
            return new PlanKey(unresolved, conflicts, coverage, crossings, M: shift);
        }

        // Уникальные пары пересекающихся рамок + рамка × препятствие своей оси.
        private static int Conflicts(LabelQuad[] frames, List<Chain> owners)
        {
            int conflicts = 0;
            for (int i = 0; i < frames.Length; i++)
            {
                XyBox box = frames[i].Bounds;
                for (int j = i + 1; j < frames.Length; j++)
                {
                    conflicts += box.Overlaps(frames[j].Bounds) && frames[i].Intersects(frames[j]) ? 1 : 0;
                }

                Chain owner = owners[i];
                owner.ObstacleIndex.Visit(box, k => conflicts += frames[i].Intersects(owner.Obstacles.Frames[k]) ? 1 : 0);
            }

            return conflicts;
        }

        private List<LayoutLabel> Labels(int chain, int axis, bool[] keep)
        {
            string mask = new([.. keep.Select(static kept => kept ? '1' : '0')]);
            if (!_labels.TryGetValue((chain, axis, mask), out List<LayoutLabel>? labels))
            {
                Chain item = chains[chain];
                ChainFact fact = item.Fact with { PerpMm = item.AxesMm[axis], Witnesses = [.. item.Fact.Witnesses.Where((_, k) => keep[k])] };
                labels = fact.Witnesses.Count < 2 ? [] : session.ForecastLabels(document, fact, item.Type, item.Line.ShiftNormal, 0, 0);
                _labels.Add((chain, axis, mask), labels);
            }

            return labels;
        }
    }
}
