using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;
using System.Globalization;

namespace AutoDimensionModule.Services;

internal static class RoomLineMerger
{
    // Иначе пара с широким Δperp или along-gap не попадёт в кандидаты.
    private static double MergeEnvelopeFt => UnitManager.MmToFoot(Math.Max(
        DimensionThresholds.CollinearGapMm,
        DimensionThresholds.MaxMergePerpMm));

    // 09: охват по большему из двух поперечных порогов, иначе пара в одну сторону не попадёт в кандидаты.
    private static double LongMergeEnvelopeFt => UnitManager.MmToFoot(Math.Max(
        DimensionThresholds.CollinearGapMm,
        Math.Max(DimensionThresholds.CollinearMergePerpMm, DimensionThresholds.CollinearMergeSameShiftPerpMm)));

    // alongGapMm / perpMm — явные лимиты вызывающего (05: ContourCollinearPerpMm оба; 07: CollinearGapMm + SmallRoomCollinearPerpMm).
    // opposeHalfPerp (07): попутные нормали — perpMm, встречные — perpMm/2; иначе встречные не склеиваются (05).
    // own (07) — свои стены: ось склейки не дальше OwnWallMaxMm от своих стен; null (05) — не проверяется.
    // score (07) — счёт склеенной линии: встречные читают проигравшего по счёту, а у склейки его нет.
    public static List<DimLine> MergeInsideRoom(
        IReadOnlyList<DimLine> roomLines,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        double alongGapMm,
        double perpMm,
        bool opposeHalfPerp = false,
        ILookup<long, RoomHoleGridReach.Axis>? own = null,
        Func<DimLine, DimLine>? score = null)
    {
        (List<DimLine> visibleLines, List<DimLine> invisibleLines) = SeparateInvisible(roomLines);
        // +1 мм: сосед, чьи целые мм ровно на пороге, иначе вне конверта. Конверт — больший из порогов.
        List<DimLine> localMerged = MergeFixedPoint(
            visibleLines,
            UnitManager.MmToFoot(Math.Max(alongGapMm, perpMm) + 1),
            (left, right) => TryMergeInside(left, right, walls, alongGapMm, perpMm, opposeHalfPerp, own, score));
        localMerged.AddRange(invisibleLines);
        return localMerged;
    }

    // 09: только коллинеарные, длина не режет. Нормали в одну сторону — поперечный порог шире.
    // Ось и стены — как у комбинированной. Плотность не режет: ни вход, ни склейку. Invisible в проход не входит.
    public static List<DimLine> MergeLong(
        IReadOnlyList<DimLine> rawLines,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        IReadOnlyList<RoomHoleGridReach.Axis> ownWalls,
        DimensionReferenceCounter references)
        => MergeVisible(
            rawLines,
            walls,
            ownWalls,
            references,
            LongMergeEnvelopeFt,
            TryMergeLong,
            DimLineStyles.LongMerge,
            NoMinScore,
            scoreInvisible: false);

    // 10: продолжение, вложение и слияние. Зазор и счёт — у всех видимых линий до прохода.
    // walls — стены зазора; ownWalls — все стены вида для правила своих стен, по HostId.
    public static List<DimLine> Merge(
        IReadOnlyList<DimLine> rawLines,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        IReadOnlyList<RoomHoleGridReach.Axis> ownWalls,
        DimensionReferenceCounter references)
        => MergeVisible(
            rawLines,
            walls,
            ownWalls,
            references,
            MergeEnvelopeFt,
            TryJoin,
            DimLineStyles.CrossMerge,
            DimensionThresholds.MergeMinScore,
            scoreInvisible: true);

    private static List<DimLine> MergeVisible(
        IReadOnlyList<DimLine> rawLines,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        IReadOnlyList<RoomHoleGridReach.Axis> ownWalls,
        DimensionReferenceCounter references,
        double padFt,
        Func<DimLine, DimLine, IReadOnlyList<RoomHoleGridReach.Axis>, ILookup<long, RoomHoleGridReach.Axis>, bool, Join> pair,
        string style,
        double minScore,
        bool scoreInvisible)
    {
        ILookup<long, RoomHoleGridReach.Axis> own = ownWalls.ToLookup(static wall => wall.HostId);
        (List<DimLine> visible, List<DimLine> invisible) = SeparateInvisible(rawLines);
        List<DimLine> merged = Greedy(
            visible.Select(line => references.Scored(line.WithWallAxisGap(walls).WithOwnWallMean(own))),
            padFt,
            (left, right, shift) => pair(left, right, walls, own, shift),
            references,
            walls,
            own,
            style,
            minScore);
        if (scoreInvisible)
        {
            return [.. merged, .. invisible.Select(line => line.WithWallAxisGap(walls))];
        }

        merged.AddRange(invisible);
        return merged;
    }

    // Очередь — большая изопериметрическая площадь первыми (средняя по помещениям, нет помещений — 0); при равной площади — менее плотные. Дальше порядок входа.
    // Голова пробует всех соседей и берёт склейку с большим охватом —
    // сколько других её допустимых соседей склейка ещё возьмёт; так склейка не отрезает соседей, которых голова взяла бы сама.
    // Равный охват — больший счёт склейки (DimLineScore склейки + DimPairScore пары). Склейка встаёт в конец очереди. Нет пары — линия остаётся, её ещё может взять другая.
    // Плотные входят в проход наравне; плотность — коэффициент d счёта (0 или 1), отдельного отказа нет.
    // pair — правила пары и оси, склейка без замеров; замеры и счёт склейки — Measure в проходе. Охват (Reach) только спрашивает pair: склейка не меряется и не считается.
    // Счёт: общий счёт склейки меньше minScore — отказ (ScoreMiss); у 09 порога нет. В options попадают только прошедшие.
    // Лог: у каждой головы — выбор и другие допустимые склейки. Отказ стены — в строке, затем каждый perp/along с номером линии.
    private static List<DimLine> Greedy(
        IEnumerable<DimLine> scored,
        double padFt,
        Func<DimLine, DimLine, bool, Join> pair,
        DimensionReferenceCounter references,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        ILookup<long, RoomHoleGridReach.Axis> own,
        string style,
        double minScore)
    {
        List<DimLine> lines = [.. QueueOrder(scored)];
        var alive = new List<bool>(lines.Count);
        var index = new PlanXyIndex(padFt);
        var queue = new Queue<int>();
        for (int i = 0; i < lines.Count; i++)
        {
            alive.Add(true);
            Enlist(i);
        }

        var near = new List<int>();
        var options = new List<JoinOption>();
        var misses = new List<string>();
        var lonely = new List<string>();
        var packing = new PairTextPacking();
        PairTextPacking.Segment[] boundary = PackingBoundary(walls);
        while (queue.Count > 0)
        {
            int head = queue.Dequeue();
            if (!alive[head])
            {
                continue;
            }

            Near(index, RoomLineCornerJoin.PaddedEnvelope(lines[head].Span, padFt), candidate => candidate != head && alive[candidate], near);
            // Сначала пары без сдвига. Сдвиг пробуется, только если этой голове без него пары нет. Сдвинутая пара может забрать партнёра,
            // которого позже нашла бы другая голова, поэтому результат меняется и у неё.
            JoinOption? found = null;
            foreach (bool shift in new[] { false, true })
            {
                options.Clear();
                misses.Clear();
                foreach (int candidate in near)
                {
                    Join join = Measure(pair(lines[head], lines[candidate], shift), walls, own, references);
                    if (join.Line is DimLine joined)
                    {
                        PairTextPacking.Result text = references.Packing(joined, packing, boundary);
                        DimPairScore pairScore = PairScore(lines[head], lines[candidate], joined, walls) with
                        {
                            DensityRows = text.DensityRows,
                            WallBuffer = text.WallBuffer,
                        };
                        if (ScoreMiss(joined.Score!.Value, pairScore, minScore) is string scoreMiss)
                        {
                            misses.Add("#" + lines[candidate].TraceId + " " + scoreMiss);
                        }
                        else
                        {
                            options.Add(new JoinOption(candidate, joined, join.Kind, 0, pairScore, join.Oppose));
                        }
                    }
                    else if (join.Why.Length > 0)
                    {
                        misses.Add("#" + lines[candidate].TraceId + " " + join.Why);
                    }
                }

                found = Best(options, lines, pair, shift);
                if (found is not null)
                {
                    break;
                }
            }

            if (found is not JoinOption best)
            {
                if (misses.Count == 0)
                {
                    lonely.Add("#" + lines[head].TraceId);
                }
                else
                {
                    DimLineJournal.Note(style, "#" + lines[head].TraceId + " stay" + MissText(misses));
                }

                continue;
            }

            int partner = best.Partner;
            DimLine merged = best.Line with { TraceId = DimLineJournal.NextId(lines[head].TraceId, lines[partner].TraceId) };
            alive[head] = false;
            alive[partner] = false;
            index.Remove(head);
            index.Remove(partner);
            lines.Add(merged);
            alive.Add(true);
            Enlist(lines.Count - 1);
            DimLineJournal.Note(style, "#" + lines[head].TraceId + "+#" + lines[partner].TraceId
                + "→#" + merged.TraceId + " " + best.Kind
                + (best.Oppose is { Length: > 0 } opp ? " oppose=" + opp : string.Empty)
                + " reach " + best.Reach + " score " + DimLineScore.Format(best.Total) + " (" + best.Line.Score + " + " + best.Pair + ")"
                + AlternativesText(options, partner, lines) + MissText(misses));
        }

        if (lonely.Count > 0)
        {
            DimLineJournal.Note(style, "no neighbour " + string.Join(" ", lonely));
        }

        return [.. lines.Where((_, i) => alive[i])];

        void Enlist(int i)
        {
            index.Add(i, RoomLineCornerJoin.PaddedEnvelope(lines[i].Span, padFt));
            queue.Enqueue(i);
        }
    }

    internal static IEnumerable<DimLine> QueueOrder(IEnumerable<DimLine> scored)
        => scored
            .OrderByDescending(static line => line.MeanIsoperimetricAreaFtSq() ?? 0)
            .ThenByDescending(static line => line.Score!.Value.DensityStepMm);

    // 09 общий счёт не режет: нулевой порог никогда не отказывает.
    private const double NoMinScore = 0;

    // Последнее правило пары, только 10: счёт склейки (DimLineScore склейки + DimPairScore пары)
    // меньше minScore (MergeMinScore) — пары нет. Ровно порог берётся. Охват (Reach) счёт не перепроверяет: соседи в нём прошли правило как пара с головой, а не как склейка с ней.
    internal static string? ScoreMiss(DimLineScore line, DimPairScore pair, double minScore)
        => line.Total + pair.Total < minScore
            ? "score " + DimLineScore.Format(line.Total + pair.Total) + "<" + DimLineScore.Format(minScore) + " " + line.Factors() + " " + pair.Factors()
            : null;

    // Line — склейка со счётом, Kind — её вид для лога: nest (вложение), join (продолжение), merge (слияние).
    // null — пара не склеилась, Why — первое нарушенное правило с числами в мм. Пусто — не параллельны: это не пара, в лог не идёт.
    private readonly record struct Join(DimLine? Line, string Kind, string Why, string? Oppose = null)
    {
        public static Join Miss(string why) => new(null, string.Empty, why);
    }

    // Пара left и right, длина — у их общей линии joined.
    private static DimPairScore PairScore(DimLine left, DimLine right, DimLine joined, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        double gapMm = UnitManager.FootToWholeMm(Math.Abs(pair.ItemPerpOffset - pair.Frame.PerpOffset));
        double rooms = DimPairScore.RoomsShare(left.Rooms.Count > 0, right.Rooms.Count > 0, SharesRoom(left, right));
        double between = DimPairScore.BetweenShare(RoomHoleGridReach.WallBetweenCoverage(pair.Frame.Span, pair.ItemSpan, walls));
        double shift = DimPairScore.ShiftShare(left.ShiftOpposes(right));
        return DimPairScore.Of(gapMm, rooms, between, shift, UnitManager.FootToWholeMm(joined.Length));
    }

    // Line — склейка со своими замерами и счётом линии. Pair — счёт пары, только для выбора и лога. Total — счёт склейки.
    // Reach — сколько ещё соседей головы эта склейка возьмёт.
    private readonly record struct JoinOption(int Partner, DimLine Line, string Kind, int Reach, DimPairScore Pair, string? Oppose = null)
    {
        public double Total => Line.Score!.Value.Total + Pair.Total;
    }

    // Больший охват, затем больший счёт; в допуске от максимума — меньший TraceId соседа. Охват пишется в options для лога.
    private static JoinOption? Best(
        List<JoinOption> options,
        List<DimLine> lines,
        Func<DimLine, DimLine, bool, Join> pair,
        bool shift)
    {
        int maxReach = -1;
        double maxScore = double.NegativeInfinity;
        for (int i = 0; i < options.Count; i++)
        {
            JoinOption option = options[i] with { Reach = Reach(options[i], options, lines, pair, shift) };
            options[i] = option;
            if (option.Reach > maxReach)
            {
                maxReach = option.Reach;
                maxScore = option.Total;
            }
            else if (option.Reach == maxReach)
            {
                maxScore = Math.Max(maxScore, option.Total);
            }
        }

        JoinOption? best = null;
        foreach (JoinOption option in options)
        {
            if (option.Reach == maxReach && maxScore - option.Total <= 1e-9
                && (best is not JoinOption have
                    || lines[option.Partner].TraceId < lines[have.Partner].TraceId))
            {
                best = option;
            }
        }

        return best;
    }

    private static PairTextPacking.Segment[] PackingBoundary(IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        var boundary = new List<PairTextPacking.Segment>(walls.Count * 4);
        foreach (RoomHoleGridReach.Axis wall in walls)
        {
            XYZ end = wall.Start + wall.Direction * wall.Length;
            XYZ side = XYZ.BasisZ.CrossProduct(wall.Direction) * wall.HalfWidth;
            XYZ[] corners = [wall.Start + side, end + side, end - side, wall.Start - side];
            for (int i = 0; i < corners.Length; i++)
            {
                XYZ start = corners[i];
                XYZ next = corners[(i + 1) % corners.Length];
                boundary.Add(new(new(start.X, start.Y), new(next.X, next.Y)));
            }
        }

        return [.. boundary];
    }

    // Сколько других допустимых соседей головы склейка ещё возьмёт. Только да/нет: склейка не меряется и не считается.
    private static int Reach(
        JoinOption option,
        List<JoinOption> options,
        List<DimLine> lines,
        Func<DimLine, DimLine, bool, Join> pair,
        bool shift)
    {
        if (options.Count < 2)
        {
            return 0;
        }

        int reach = 0;
        foreach (JoinOption other in options)
        {
            if (other.Partner != option.Partner
                && pair(option.Line, lines[other.Partner], shift).Line is not null)
            {
                reach++;
            }
        }

        return reach;
    }

    private static string AlternativesText(List<JoinOption> options, int partner, List<DimLine> lines)
    {
        string[] alternatives = [.. options
            .Where(option => option.Partner != partner)
            .Select(option => "#" + lines[option.Partner].TraceId + " " + option.Kind
                + (option.Oppose is { Length: > 0 } opp ? " oppose=" + opp : string.Empty)
                + " reach " + option.Reach + " score " + DimLineScore.Format(option.Total))];
        return alternatives.Length == 0 ? string.Empty : " | alt " + string.Join(", ", alternatives);
    }

    // Слева от gap — правило (стена, счёт). Справа — пара просто далеко: perp/along, факт>порог.
    private static string MissText(List<string> misses)
    {
        if (misses.Count == 0)
        {
            return string.Empty;
        }

        var held = new List<string>();
        var gap = new List<string>();
        foreach (string miss in misses)
        {
            int space = miss.IndexOf(' ');
            string why = space < 0 ? string.Empty : miss.Substring(space + 1);
            if (why.StartsWith("perp ", StringComparison.Ordinal) || why.StartsWith("along ", StringComparison.Ordinal))
            {
                gap.Add(miss);
            }
            else
            {
                held.Add(miss);
            }
        }

        if (held.Count == 0)
        {
            return " | gap " + string.Join(", ", misses);
        }

        string text = " | " + string.Join(", ", held);
        return gap.Count == 0 ? text : text + " | gap " + string.Join(", ", gap);
    }

    private static string WholeMm(double ft) => UnitManager.FootToWholeMm(Math.Abs(ft)).ToString("0", CultureInfo.InvariantCulture);

    private static string Mm(double mm) => mm.ToString("0", CultureInfo.InvariantCulture);

    // 05: до неподвижной точки, idx поглощает кандидатов с other > last. null — пара не склеивается.
    private static List<DimLine> MergeFixedPoint(
        IReadOnlyList<DimLine> rawLines,
        double padFt,
        Func<DimLine, DimLine, DimLine?> tryMerge)
    {
        var lines = new List<DimLine>(rawLines);
        int count = lines.Count;
        bool[] alive = [.. Enumerable.Repeat(true, count)];
        var near = new List<int>();
        bool mergedAny = true;
        while (mergedAny)
        {
            mergedAny = false;
            var index = new PlanXyIndex(padFt);
            for (int i = 0; i < count; i++)
            {
                if (alive[i])
                {
                    index.Add(i, RoomLineCornerJoin.PaddedEnvelope(lines[i].Span, padFt));
                }
            }

            for (int idx = 0; idx < count; idx++)
            {
                if (!alive[idx])
                {
                    continue;
                }

                int last = idx;
                while (Take(index, idx, last, out int other) is DimLine merged)
                {
                    lines[idx] = merged with { TraceId = DimLineJournal.NextId(lines[idx].TraceId, lines[other].TraceId) };
                    alive[other] = false;
                    mergedAny = true;
                    last = other;
                }
            }
        }

        return [.. lines.Where((_, i) => alive[i])];

        DimLine? Take(PlanXyIndex index, int idx, int last, out int other)
        {
            Near(index, RoomLineCornerJoin.PaddedEnvelope(lines[idx].Span, padFt), candidate => candidate > idx && alive[candidate], near);
            foreach (int candidate in near)
            {
                if (candidate > last && alive[candidate] && tryMerge(lines[idx], lines[candidate]) is DimLine result)
                {
                    other = candidate;
                    return result;
                }
            }

            other = 0;
            return null;
        }
    }

    // Кандидаты в конверте по возрастанию номера.
    private static void Near(PlanXyIndex index, XyBox box, Func<int, bool> keep, List<int> into)
    {
        into.Clear();
        index.Visit(box, candidate =>
        {
            if (keep(candidate))
            {
                into.Add(candidate);
            }
        });
        into.Sort();
    }

    // Invisible — все грани Invisible.
    private static (List<DimLine> Visible, List<DimLine> Invisible) SeparateInvisible(IReadOnlyList<DimLine> lines)
    {
        var visible = new List<DimLine>(lines.Count);
        var invisible = new List<DimLine>();

        foreach (DimLine line in lines)
        {
            if (line.Weight == BoundaryWeight.Invisible)
            {
                invisible.Add(line);
            }
            else
            {
                visible.Add(line);
            }
        }

        return (visible, invisible);
    }


    // Δperp по весу (разный — среднее), одно помещение — плюс добавка, друг на друга — порог вдвое. Вдоль вес не влияет.
    // null — пара; иначе нарушенный порог. Параллельность проверяет вызывающий.
    private static string? PairMiss(MergeFrame pair)
    {
        double perpMm = BoundaryWeightExtensions.MergePerpGapMm(pair.Frame.Weight, pair.Item.Weight);
        if (SharesRoom(pair.Frame, pair.Item))
        {
            perpMm += DimensionThresholds.SameRoomMergePerpExtraMm;
        }

        if (pair.Frame.ShiftOpposes(pair.Item))
        {
            perpMm /= 2.0;
        }

        return GapMiss(pair, perpMm);
    }

    // null — оба зазора в пороге (вдоль — CollinearGapMm). Иначе первое нарушенное: поперёк, затем вдоль.
    private static string? GapMiss(MergeFrame pair, double perpMm)
    {
        double gapMm = DimensionThresholds.CollinearGapMm;
        if (!pair.ParallelWithin(perpMm))
        {
            return "perp " + WholeMm(pair.ItemPerpOffset - pair.Frame.PerpOffset) + ">" + Mm(perpMm);
        }

        return pair.AlongConnected(UnitManager.MmToFoot(gapMm))
            ? null
            : "along " + WholeMm(Math.Max(pair.ItemAlongMin - pair.Frame.AlongMax, pair.Frame.AlongMin - pair.ItemAlongMax)) + ">" + Mm(gapMm);
    }

    // Обе без помещения добавку не получают.
    private static bool SharesRoom(DimLine left, DimLine right)
    {
        IReadOnlyList<RoomRef> leftRooms = left.Rooms;
        IReadOnlyList<RoomRef> rightRooms = right.Rooms;
        foreach (RoomRef room in leftRooms)
        {
            foreach (RoomRef other in rightRooms)
            {
                if (room.Id == other.Id)
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Ось — крайняя по нормали сдвига; встречные (07) — ось проигравшего по счёту. Вес — меньший приоритет (большее значение). HostId и причина — у этой линии.
    // Пустой набор своих стен: 06 их не передаёт, правило «свои стены» при этом не мешает.
    private static readonly ILookup<long, RoomHoleGridReach.Axis> NoOwnWalls = Array.Empty<RoomHoleGridReach.Axis>().ToLookup(static wall => wall.HostId);

    private static DimLine? TryMergeInside(
        DimLine left,
        DimLine right,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        double alongGapMm,
        double perpMm,
        bool opposeHalfPerp,
        ILookup<long, RoomHoleGridReach.Axis>? own,
        Func<DimLine, DimLine>? score)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        bool perpOk = opposeHalfPerp ? pair.ParallelWithinByShift(perpMm) : pair.SameShiftWithin(perpMm);
        if (!perpOk || !pair.AlongConnected(UnitManager.MmToFoot(alongGapMm)))
        {
            return null;
        }

        // Ось этапа и стеновые правила — RoomMergePair (те же, что у 09 и 10).
        RoomLineCornerJoin.AxisSpan preferred = RoomMergePair.PreferredInside(pair);
        (RoomLineCornerJoin.AxisSpan? walled, _, _) = RoomMergePair.WallRuledAxis(
            pair, preferred, walls, own ?? NoOwnWalls, allowShift: true);
        if (walled is not RoomLineCornerJoin.AxisSpan chosen)
        {
            return null;
        }

        // Новая линия берёт нормаль оси этапа (у встречных — проигравшего). Ось, которую дала стена или AxisOnLine, строится в нормали рамы: переворачиваем, позиция та же.
        RoomLineCornerJoin.AxisSpan axis = chosen.ShiftNormal.DotProduct(preferred.ShiftNormal) < 0 ? chosen.Reversed : chosen;

        DimLine source = pair.Frame.Weight >= pair.Item.Weight ? pair.Frame : pair.Item;
        DimLine merged = Measured(Build(pair, axis) with
        {
            Weight = source.Weight,
            HostId = source.HostId,
            WeightWhy = source.WeightWhy,
        }, walls, own: null, references: null);
        DimLine scored = score?.Invoke(merged) ?? merged;
        return scored;
    }

    // Свой жадный проход. Поперёк — CollinearMergePerpMm, нормали в одну сторону — CollinearMergeSameShiftPerpMm.
    // Вес, общее помещение и порог комбинированной не читаются. Плотность не режет. Стены — как у комбинированной.
    private static Join TryMergeLong(
        DimLine left,
        DimLine right,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        ILookup<long, RoomHoleGridReach.Axis> own,
        bool shift)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        if (!VectorHelper.IsParallel(pair.Frame.Direction, pair.Item.Direction))
        {
            return Join.Miss(string.Empty);
        }

        double perpMm = pair.Frame.ShiftNormal.DotProduct(pair.Item.ShiftNormal) > 0
            ? DimensionThresholds.CollinearMergeSameShiftPerpMm
            : DimensionThresholds.CollinearMergePerpMm;
        return GapMiss(pair, perpMm) is string miss
            ? Join.Miss(miss)
            : TryJoin(pair, walls, own, shift, weightPerp: false);
    }

    // Комбинированная: пара (PairMiss). Коллинеарная PairMiss не зовёт — свой поперёк уже проверен.
    // Стены — BlockingParallelWall и OwnWallMaxMm. Вдоль: короткая внутри длинной с выступом торца ≤ CollinearGapMm — вложение,
    // стык без перекрытия — продолжение, перекрытие с большим выступом — слияние. Поперечный сдвиг — AxisPerp.
    // На одной оси положение то же. Правила оси (стены) — у этой оси. Первое нарушенное — в Why.
    // Склейка без замеров: замеры и счёт — Measure; общий счёт пары — ScoreMiss в проходе.
    private static Join TryJoin(
        DimLine left,
        DimLine right,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        ILookup<long, RoomHoleGridReach.Axis> own,
        bool shift)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        return VectorHelper.IsParallel(pair.Frame.Direction, pair.Item.Direction)
            ? TryJoin(pair, walls, own, shift)
            : Join.Miss(string.Empty);
    }

    // Пара уже параллельна.
    private static Join TryJoin(
        MergeFrame pair,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        ILookup<long, RoomHoleGridReach.Axis> own,
        bool shift,
        bool weightPerp = true)
    {
        if (weightPerp && PairMiss(pair) is string pairMiss)
        {
            return Join.Miss(pairMiss);
        }

        bool nested = RoomHoleGridReach.CoversShortLine(
            pair.Frame.AlongMin, pair.Frame.AlongMax, pair.ItemAlongMin, pair.ItemAlongMax, DimensionThresholds.CollinearGapMm);
        bool merge = !nested && pair.ItemAlongMax > pair.Frame.AlongMin && pair.ItemAlongMin < pair.Frame.AlongMax;
        string kind = nested ? "nest" : merge ? "merge" : "join";
        return TryBuildAwayFromWall(pair, walls, own, kind, shift);
    }

    // Встречные: нормаль в сторону большего WallAxisGapMm до любой стены, равенство — нормаль рамы.
    // Коллинеарные в пределах RoomMergePair.CollinearSameLineMm: ось не сдвигается, свои стены и пол до стены не применяются.
    private static Join TryBuildAwayFromWall(
        MergeFrame pair,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        ILookup<long, RoomHoleGridReach.Axis> own,
        string kind,
        bool allowShift)
    {
        // Стены у сдвинутых линий — в базисе рамы, до выбора стороны нормали: сторона на ответ не влияет.
        (RoomLineCornerJoin.AxisSpan? walled, bool shifted, string why) = RoomMergePair.WallRuledAxis(
            pair, pair.SpanAt(pair.AxisPerp), walls, own, allowShift);
        if (walled is not RoomLineCornerJoin.AxisSpan axis)
        {
            return Join.Miss(why);
        }

        if (shifted)
        {
            kind += " shift";
        }

        int wallGapMm = RoomHoleGridReach.AxisGapMm(axis, walls);
        string? oppose = null;
        if (pair.Item.ShiftOpposes(pair.Frame))
        {
            int backGapMm = RoomHoleGridReach.AxisGapMm(axis.Reversed, walls);
            if (backGapMm > wallGapMm)
            {
                oppose = OpposeNote(axis.ShiftNormal, wallGapMm, axis.Reversed.ShiftNormal, backGapMm, "<");
                axis = axis.Reversed;
            }
            else
            {
                oppose = OpposeNote(axis.Reversed.ShiftNormal, backGapMm, axis.ShiftNormal, wallGapMm, "<=");
            }
        }

        return new Join(Build(pair, axis, oppose), kind, string.Empty, oppose);
    }

    private static string OpposeNote(XYZ loser, int loserGap, XYZ winner, int winnerGap, string cmp)
        => DimLineLogText.NormalLabel(loser) + ":" + FormatGap(loserGap) + cmp + DimLineLogText.NormalLabel(winner) + ":" + FormatGap(winnerGap);

    private static string FormatGap(int gapMm) => gapMm == int.MaxValue ? "max" : gapMm.ToString();

    // Замеры и счёт склейки: ось стены, зазоры, свои стены, DimLineScore.
    private static Join Measure(Join join, IReadOnlyList<RoomHoleGridReach.Axis> walls, ILookup<long, RoomHoleGridReach.Axis> own, DimensionReferenceCounter references)
        => join.Line is DimLine built ? join with { Line = Measured(built, walls, own, references) } : join;

    // Периметр: ближайшая ось стены новой линии. Комната ось стены не носит.
    // Счёт, оба зазора и свои стены — по уже построенной линии, без близости, помещений и стены между линиями пары.
    // До сдвига (склейка в помещение) зазор не пишется: его меряет следующий шаг. own null — счёт не пишет o (references null).
    private static DimLine Measured(
        DimLine line,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        ILookup<long, RoomHoleGridReach.Axis>? own,
        DimensionReferenceCounter? references)
    {
        DimLine bare = line with { WallAxes = null };
        DimLine placed = line.IsPerimeter ? bare.WithWallAxis(walls) : bare;
        if (references is null)
        {
            return placed;
        }

        DimLine gapped = placed.WithWallAxisGap(walls);
        return references.Scored(own is null ? gapped : gapped.WithOwnWallMean(own));
    }

    // Направление — биссектриса. Отрезок прежней оси переносится в этот базис, положение середины сохраняется.
    // target — новая ось в базисе рамы, нормаль сдвига берётся с её стороны.
    // Помещения, хорды и Id — уникальные обеих; коэффициент веса — среднее двух. Замеры оси ставит Measured.
    private static DimLine Build(MergeFrame pair, RoomLineCornerJoin.AxisSpan target, string? oppose = null)
    {
        DimLine frame = pair.Frame;
        DimLine item = pair.Item;
        XYZ direction = VectorHelper.MeanDirection(frame.Direction, item.Direction);
        XYZ shiftNormal = VectorHelper.ShiftToward(direction, target.ShiftNormal);
        (double alongMin, double alongMax, double perp) = SegmentMergePredicate.ProjectInto(
            direction,
            shiftNormal,
            target.Direction,
            target.ShiftNormal,
            target.AlongMin,
            target.AlongMax,
            target.PerpOffset);
        DimLine[] lines = [frame, item];
        DimLine weightSource = frame.Weight.Combine(item.Weight) == frame.Weight ? frame : item;
        IReadOnlyList<ElementId> own = [.. frame.OwnBoundaryElementIds.Union(item.OwnBoundaryElementIds)];
        // Свой Id не остаётся в принятых: подпись своего перекрывает чужую.
        Dictionary<long, string> adopted = DimLine.UnionAdopted(lines);
        foreach (ElementId id in own)
        {
            adopted.Remove(ElementIdHelper.GetRaw(id));
        }

        return new DimLine(direction, shiftNormal, alongMin, alongMax, perp, DimLine.UnionRooms(frame, item))
        {
            Weight = weightSource.Weight,
            HostId = weightSource.HostId,
            WeightWhy = weightSource.WeightWhy,
            DimensionElementIds = DimLine.UnionDimensionElementIds(lines),
            Chords = DistinctChords(frame.Chords, item.Chords),
            OwnBoundaryElementIds = own,
            Adopted = adopted,
            WeightShare = ((frame.WeightShare ?? DimLineScore.WeightShare(frame.Weight))
                + (item.WeightShare ?? DimLineScore.WeightShare(item.Weight))) / 2,
            PerpendicularOnly = frame.PerpendicularOnly && item.PerpendicularOnly,
            StrippedIds = [.. frame.StrippedIds.Union(item.StrippedIds)],
            Oppose = oppose ?? (frame.Oppose ?? item.Oppose),
        };
    }

    // Та же ссылка хорды не пишется дважды: Attach узнаёт владельца по объекту Revit.
    private static List<Line> DistinctChords(IReadOnlyList<Line> left, IReadOnlyList<Line> right)
    {
        var chords = new List<Line>(left);
        foreach (Line chord in right)
        {
            if (!chords.Exists(have => ReferenceEquals(have, chord)))
            {
                chords.Add(chord);
            }
        }

        return chords;
    }
}
