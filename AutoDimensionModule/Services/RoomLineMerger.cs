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

    public static List<DimLine> MergeInsideRoom(
        IReadOnlyList<DimLine> roomLines,
        IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        (List<DimLine> visibleLines, List<DimLine> invisibleLines) = SeparateInvisible(roomLines);
        List<DimLine> localMerged = MergeFixedPoint(
            visibleLines,
            UnitManager.MmToFoot(DimensionThresholds.ContourCollinearPerpMm),
            (left, right) => TryMergeInside(left, right, walls));
        localMerged.AddRange(invisibleLines);
        return localMerged;
    }

    // 08: только коллинеарные, нормали сдвига в одну сторону, обе не короче порога.
    // Ось, стены и плотность — те же правила, что у жадной. Короткие, плотные и Invisible остаются.
    public static List<DimLine> MergeLong(
        IReadOnlyList<DimLine> rawLines,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        IReadOnlyList<RoomHoleGridReach.Axis> ownWalls,
        DimensionReferenceCounter references)
    {
        ILookup<long, RoomHoleGridReach.Axis> own = ownWalls.ToLookup(static wall => wall.HostId);
        (List<DimLine> visible, List<DimLine> invisible) = SeparateInvisible(rawLines);
        var longs = new List<DimLine>();
        var rest = new List<DimLine>();
        var dense = new List<string>();
        foreach (DimLine line in visible)
        {
            if (UnitManager.FootToWholeMm(line.Length) < DimensionThresholds.CollinearMergeMinLengthMm)
            {
                rest.Add(line);
                continue;
            }

            DimLine scored = references.Scored(line.WithWallAxisGap(walls));
            if (scored.Score!.Value.Critical)
            {
                dense.Add("#" + line.TraceId);
                rest.Add(scored);
            }
            else
            {
                longs.Add(scored);
            }
        }

        if (dense.Count > 0)
        {
            DimLineJournal.Note(DimLineStyles.LongMerge, "dense, out of pass: " + string.Join(" ", dense));
        }

        double padFt = UnitManager.MmToFoot(Math.Max(
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.ContourCollinearPerpMm));
        List<DimLine> merged = MergeFixedPoint(
            longs,
            padFt,
            (left, right) => TryMergeLong(left, right, walls, own, references));
        merged.AddRange(rest);
        merged.AddRange(invisible);
        return merged;
    }

    // 09: продолжение, вложение и слияние одним жадным проходом. Зазор и счёт — у всех видимых линий до прохода.
    // Очередь — по плотности граней, менее плотные первыми. Голова пробует всех соседей и берёт склейку с большим охватом —
    // сколько других её допустимых соседей склейка ещё возьмёт; так склейка не отрезает соседей, которых голова взяла бы сама.
    // Равный охват — больший DimLineScore. Склейка встаёт в конец очереди. Нет пары — линия остаётся, её ещё может взять другая.
    // Invisible и плотные (Critical) в проход не входят; склейка плотнее критической не допускается (последнее правило TryJoin).
    // Лог: у каждой головы — выбор и другие допустимые склейки. Отказ стены — в строке; perp/along, если отказа стены нет.
    // Иначе perp/along — счётчик: они не причина, по которой близкая пара осталась.
    // walls — стены зазора; ownWalls — все стены вида для правила своих стен, по HostId.
    public static List<DimLine> Merge(
        IReadOnlyList<DimLine> rawLines,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        IReadOnlyList<RoomHoleGridReach.Axis> ownWalls,
        DimensionReferenceCounter references)
    {
        ILookup<long, RoomHoleGridReach.Axis> own = ownWalls.ToLookup(static wall => wall.HostId);
        (List<DimLine> visible, List<DimLine> invisible) = SeparateInvisible(rawLines);
        double padFt = MergeEnvelopeFt;
        List<DimLine> lines = [.. visible
            .Select(line => references.Scored(line.WithWallAxisGap(walls)))
            .OrderBy(static line => line.Score!.Value.RefsPerMetre)];
        var alive = new List<bool>(lines.Count);
        var index = new PlanXyIndex(padFt);
        var queue = new Queue<int>();
        var dense = new List<string>();
        for (int i = 0; i < lines.Count; i++)
        {
            alive.Add(true);
            if (lines[i].Score!.Value.Critical)
            {
                dense.Add("#" + lines[i].TraceId);
            }
            else
            {
                Enlist(i);
            }
        }

        if (dense.Count > 0)
        {
            DimLineJournal.Note(DimLineStyles.CrossMerge, "dense, out of pass: " + string.Join(" ", dense));
        }

        var near = new List<int>();
        var options = new List<JoinOption>();
        var misses = new List<string>();
        var lonely = new List<string>();
        while (queue.Count > 0)
        {
            int head = queue.Dequeue();
            if (!alive[head])
            {
                continue;
            }

            Near(index, Envelope(lines[head], padFt), candidate => candidate != head && alive[candidate], near);
            options.Clear();
            misses.Clear();
            foreach (int candidate in near)
            {
                Join join = TryJoin(lines[head], lines[candidate], walls, own, references);
                if (join.Line is DimLine joined)
                {
                    options.Add(new JoinOption(
                        candidate,
                        joined,
                        join.Kind,
                        0,
                        PairScore(lines[head], lines[candidate], joined).Score!.Value));
                }
                else if (join.Why.Length > 0)
                {
                    misses.Add("#" + lines[candidate].TraceId + " " + join.Why);
                }
            }

            if (Best(options, lines, walls, own, references) is not JoinOption best)
            {
                if (misses.Count == 0)
                {
                    lonely.Add("#" + lines[head].TraceId);
                }
                else
                {
                    DimLineJournal.Note(DimLineStyles.CrossMerge, "#" + lines[head].TraceId + " alone" + MissText(misses));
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
            DimLineJournal.Note(DimLineStyles.CrossMerge, "#" + lines[head].TraceId + "+#" + lines[partner].TraceId
                + "→#" + merged.TraceId + " " + best.Kind + " reach " + best.Reach + " score " + best.Decision
                + AlternativesText(options, partner, lines) + MissText(misses));
        }

        if (lonely.Count > 0)
        {
            DimLineJournal.Note(DimLineStyles.CrossMerge, "no parallel neighbours: " + string.Join(" ", lonely));
        }

        return [.. lines.Where((_, i) => alive[i]), .. invisible.Select(line => line.WithWallAxisGap(walls))];

        void Enlist(int i)
        {
            index.Add(i, Envelope(lines[i], padFt));
            queue.Enqueue(i);
        }
    }

    // Line — склейка со счётом, Kind — её вид для лога: nest (вложение), join (продолжение), merge (слияние); суффикс -mid — средняя ось.
    // null — пара не склеилась, Why — первое нарушенное правило с числами в мм. Пусто — не параллельны: это не пара, в лог не идёт.
    private readonly record struct Join(DimLine? Line, string Kind, string Why)
    {
        public static Join Miss(string why) => new(null, string.Empty, why);
    }

    private static DimLine PairScore(DimLine left, DimLine right, DimLine joined)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        double gapMm = UnitManager.FootToWholeMm(Math.Abs(pair.ItemPerpOffset - pair.Frame.PerpOffset));
        double rooms = DimLineScore.RoomsShare(left.Rooms.Count > 0, right.Rooms.Count > 0, SharesRoom(left, right));
        return joined with { Score = joined.Score!.Value.WithPair(gapMm, rooms) };
    }

    // Line — склейка со своими замерами. Decision — тот же счёт плюс близость и помещения пары, только для выбора и лога.
    // Reach — сколько ещё соседей головы эта склейка возьмёт.
    private readonly record struct JoinOption(int Partner, DimLine Line, string Kind, int Reach, DimLineScore Decision);

    // Больший охват, затем больший счёт; равенство — раньше найденный. Охват пишется в options для лога.
    private static JoinOption? Best(
        List<JoinOption> options,
        List<DimLine> lines,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        ILookup<long, RoomHoleGridReach.Axis> own,
        DimensionReferenceCounter references)
    {
        JoinOption? best = null;
        for (int i = 0; i < options.Count; i++)
        {
            JoinOption option = options[i] with { Reach = Reach(options[i], options, lines, walls, own, references) };
            options[i] = option;
            if (best is not JoinOption have
                || option.Reach > have.Reach
                || (option.Reach == have.Reach && option.Decision.Total > have.Decision.Total))
            {
                best = option;
            }
        }

        return best;
    }

    // Сколько других допустимых соседей головы склейка ещё возьмёт.
    private static int Reach(
        JoinOption option,
        List<JoinOption> options,
        List<DimLine> lines,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        ILookup<long, RoomHoleGridReach.Axis> own,
        DimensionReferenceCounter references)
    {
        if (options.Count < 2)
        {
            return 0;
        }

        int reach = 0;
        foreach (JoinOption other in options)
        {
            if (other.Partner != option.Partner && TryJoin(option.Line, lines[other.Partner], walls, own, references).Line is not null)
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
                + " reach " + option.Reach + " score " + option.Decision.Total.ToString("0.##", CultureInfo.InvariantCulture))];
        return alternatives.Length == 0 ? string.Empty : " | alt " + string.Join(", ", alternatives);
    }

    // Отказ стены — целиком и раньше. Один только зазор — прежний список. И зазор, и стена — стена и счётчик perp/along.
    private static string MissText(List<string> misses)
    {
        if (misses.Count == 0)
        {
            return string.Empty;
        }

        var held = new List<string>();
        int gap = 0;
        foreach (string miss in misses)
        {
            int space = miss.IndexOf(' ');
            string why = space < 0 ? string.Empty : miss.Substring(space + 1);
            if (why.StartsWith("perp ", StringComparison.Ordinal) || why.StartsWith("along ", StringComparison.Ordinal))
            {
                gap++;
            }
            else
            {
                held.Add(miss);
            }
        }

        if (held.Count == 0)
        {
            return " | miss " + string.Join(", ", misses);
        }

        string text = " | " + string.Join(", ", held);
        return gap == 0 ? text : text + " | perp/along " + gap;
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
                    index.Add(i, Envelope(lines[i], padFt));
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
            Near(index, Envelope(lines[idx], padFt), candidate => candidate > idx && alive[candidate], near);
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

    private static XyBox Envelope(DimLine line, double padFt) => RoomLineCornerJoin.PaddedEnvelope(line.Span, padFt);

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


    // Рама — более длинная. Охват вдоль — от крайней до крайней.
    internal readonly record struct MergeFrame(DimLine Frame, DimLine Item, double ItemAlongMin, double ItemAlongMax, double ItemPerpOffset)
    {
        public double AlongMin => Math.Min(Frame.AlongMin, ItemAlongMin);
        public double AlongMax => Math.Max(Frame.AlongMax, ItemAlongMax);
        public double FarthestPerpOffset => Math.Max(Frame.PerpOffset, ItemPerpOffset);
        public double MidPerpOffset => (Frame.PerpOffset + ItemPerpOffset) / 2.0;

        public RoomLineCornerJoin.AxisSpan SpanAt(double perpOffset)
            => new(Frame.Direction, Frame.ShiftNormal, AlongMin, AlongMax, perpOffset);

        // Короткая до склейки, в базисе рамы.
        public RoomLineCornerJoin.AxisSpan ItemSpan
            => new(Frame.Direction, Frame.ShiftNormal, ItemAlongMin, ItemAlongMax, ItemPerpOffset);

        // Параллельны, |Δperp| ≤ perpMaxFt, нормали сдвига любые. Вдоль проверяет вызывающий.
        public bool ParallelWithin(double perpMaxFt)
            => VectorHelper.IsParallel(Frame.Direction, Item.Direction)
                && SegmentMergePredicate.WithinPerpGap(Frame.PerpOffset, ItemPerpOffset, perpMaxFt);

        // То же, нормали сдвига в одну сторону.
        public bool SameShiftWithin(double perpMaxFt) => ParallelWithin(perpMaxFt) && Frame.ShiftNormal.DotProduct(Item.ShiftNormal) > 0;

        // То же, нормали сдвига друг на друга.
        public bool OppositeShiftWithin(double perpMaxFt) => ParallelWithin(perpMaxFt) && Frame.ShiftNormal.DotProduct(Item.ShiftNormal) < 0;

        public bool AlongConnected(double gapFt)
            => SegmentMergePredicate.AlongConnected(Frame.AlongMin, Frame.AlongMax, ItemAlongMin, ItemAlongMax, gapFt);

        public static MergeFrame Of(DimLine left, DimLine right)
        {
            (DimLine frame, DimLine item) = right.Length > left.Length ? (right, left) : (left, right);
            (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = item.ProjectInto(frame);
            return new MergeFrame(frame, item, itemAlongMin, itemAlongMax, itemPerpOffset);
        }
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

        if (!pair.ParallelWithin(UnitManager.MmToFoot(perpMm)))
        {
            return "perp " + WholeMm(pair.ItemPerpOffset - pair.Frame.PerpOffset) + ">" + Mm(perpMm);
        }

        double gapMm = DimensionThresholds.CollinearGapMm;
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

    // Ось — середина. Зазор между торцами — тот же допуск, что и |Δperp|.
    // Вес — меньший приоритет (большее значение). HostId и причина — у этой линии.
    private static DimLine? TryMergeInside(
        DimLine left,
        DimLine right,
        IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        double collinearFt = UnitManager.MmToFoot(DimensionThresholds.ContourCollinearPerpMm);
        if (!pair.SameShiftWithin(collinearFt) || !pair.AlongConnected(collinearFt))
        {
            return null;
        }

        DimLine source = pair.Frame.Weight >= pair.Item.Weight ? pair.Frame : pair.Item;
        return Measured(Build(pair, pair.SpanAt(pair.MidPerpOffset)) with
        {
            Weight = source.Weight,
            HostId = source.HostId,
            WeightWhy = source.WeightWhy,
        }, walls, references: null);
    }

    // Коллинеарны и нормали в одну сторону — дальше те же стены и плотность, что у жадной склейки.
    private static DimLine? TryMergeLong(
        DimLine left,
        DimLine right,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        ILookup<long, RoomHoleGridReach.Axis> own,
        DimensionReferenceCounter references)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        if (!pair.SameShiftWithin(UnitManager.MmToFoot(DimensionThresholds.ContourCollinearPerpMm))
            || !pair.AlongConnected(UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm)))
        {
            return null;
        }

        Join join = TryJoin(left, right, walls, own, references);
        if (join.Line is not DimLine joined)
        {
            return null;
        }

        DimLineJournal.Note(DimLineStyles.LongMerge, "#" + left.TraceId + "+#" + right.TraceId + " " + join.Kind);
        return joined;
    }

    // Пороги слияния попутных у всех вариантов: пара (PairMiss),
    // сдвинутая линия пары до параллельной стены у её отрезка — MergeWallAxisMinMm; эта линия уже была ближе с той же стороны — не ближе её зазора,
    // от своих стен — SameShiftOwnWallMaxMm или OppositeShiftOwnWallMaxMm. Вдоль, в базисе рамы: короткая внутри длинной с выступом торца ≤ CollinearGapMm — вложение,
    // стык без перекрытия — продолжение, перекрытие с большим выступом — слияние. У всех трёх ось самая дальняя,
    // не прошла правила оси (стены, плотность) — средняя. Правила — по порядку, первое нарушенное — в Why.
    private static Join TryJoin(
        DimLine left,
        DimLine right,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        ILookup<long, RoomHoleGridReach.Axis> own,
        DimensionReferenceCounter references)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        if (!VectorHelper.IsParallel(pair.Frame.Direction, pair.Item.Direction))
        {
            return Join.Miss(string.Empty);
        }

        if (PairMiss(pair) is string pairMiss)
        {
            return Join.Miss(pairMiss);
        }

        bool nested = RoomHoleGridReach.CoversShortLine(
            pair.Frame.AlongMin, pair.Frame.AlongMax, pair.ItemAlongMin, pair.ItemAlongMax, DimensionThresholds.CollinearGapMm);
        bool merge = !nested && pair.ItemAlongMax > pair.Frame.AlongMin && pair.ItemAlongMin < pair.Frame.AlongMax;
        string kind = nested ? "nest" : merge ? "merge" : "join";
        Join farthest = TryBuildAwayFromWall(pair, pair.FarthestPerpOffset, walls, own, references, kind);
        if (farthest.Line is not null || pair.FarthestPerpOffset == pair.MidPerpOffset)
        {
            return farthest;
        }

        Join middle = TryBuildAwayFromWall(pair, pair.MidPerpOffset, walls, own, references, kind + "-mid");
        return middle.Line is null ? Join.Miss("far " + farthest.Why + " mid " + middle.Why) : middle;
    }

    // Вложение: длинная перекрывает короткую с допуском CollinearGapMm, нормали друг на друга, |Δperp| ≤ perpMaxMm.
    internal static bool IsNestedSpan(MergeFrame pair, double perpMaxMm)
        => pair.OppositeShiftWithin(UnitManager.MmToFoot(perpMaxMm))
            && RoomHoleGridReach.CoversShortLine(
                pair.Frame.AlongMin,
                pair.Frame.AlongMax,
                pair.ItemAlongMin,
                pair.ItemAlongMax,
                DimensionThresholds.CollinearGapMm);

    // Встречные: нормаль в сторону большего WallAxisGapMm до любой стены, равенство — нормаль рамы.
    // Последнее правило: склеенная линия не плотнее критической (ReferenceCriticalSpacingMm).
    private static Join TryBuildAwayFromWall(
        MergeFrame pair,
        double perpOffset,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        ILookup<long, RoomHoleGridReach.Axis> own,
        DimensionReferenceCounter references,
        string kind)
    {
        if (OwnWallMiss(pair, perpOffset, own) is string axisMiss)
        {
            return Join.Miss(axisMiss);
        }

        // Стены у сдвинутых линий — в базисе рамы, до выбора стороны нормали: сторона на ответ не влияет.
        RoomLineCornerJoin.AxisSpan axis = pair.SpanAt(perpOffset);
        if (RoomHoleGridReach.BlockingParallelWall(axis, pair.Frame.Span, pair.ItemSpan, walls, DimensionThresholds.MergeWallAxisMinMm)
            is RoomHoleGridReach.ParallelWallBlock block)
        {
            return Join.Miss("near-wall " + block.Wall.HostId + " " + WholeMm(block.Gap) + "<" + block.BoundMm);
        }

        int wallGapMm = RoomHoleGridReach.AxisGapMm(axis, walls);
        if (pair.Item.ShiftOpposes(pair.Frame) && RoomHoleGridReach.AxisGapMm(axis.Reversed, walls) is int backGapMm && backGapMm > wallGapMm)
        {
            axis = axis.Reversed;
        }

        DimLine joined = Measured(Build(pair, axis), walls, references);
        DimLineScore score = joined.Score!.Value;
        return score.Critical
            ? Join.Miss("dense " + score.RefsPerMetre.ToString("0.##", CultureInfo.InvariantCulture) + " refs/m")
            : new Join(joined, kind, string.Empty);
    }

    // Свои стены — стены BoundaryElementId каждой линии пары. Новая ось не дальше порога от каждой своей параллельной стены.
    // Порог: нормали в одну сторону — SameShiftOwnWallMaxMm, друг на друга — OppositeShiftOwnWallMaxMm. null — стены держат.
    private static string? OwnWallMiss(MergeFrame pair, double newPerp, ILookup<long, RoomHoleGridReach.Axis> own)
    {
        double limitMm = pair.Frame.ShiftOpposes(pair.Item)
            ? DimensionThresholds.OppositeShiftOwnWallMaxMm
            : DimensionThresholds.SameShiftOwnWallMaxMm;
        return OwnWallMiss(pair.Frame, pair.Frame.ShiftNormal, newPerp, own, limitMm)
            ?? OwnWallMiss(pair.Item, pair.Frame.ShiftNormal, newPerp, own, limitMm);
    }

    private static string? OwnWallMiss(
        DimLine line, XYZ shiftNormal, double newPerp, ILookup<long, RoomHoleGridReach.Axis> own, double limitMm)
    {
        IEnumerable<RoomHoleGridReach.Axis> walls = line.BoundaryElementIds.SelectMany(id => own[ElementIdHelper.GetRaw(id)]);
        return RoomHoleGridReach.FarOwnWall(walls, shiftNormal, newPerp, limitMm) is var (wall, gap)
            ? "wall-axis #" + line.TraceId + " " + wall.HostId + " " + WholeMm(gap) + ">" + Mm(limitMm)
            : null;
    }

    private static double ShareOf(DimLine line) => line.WeightShare ?? DimLineScore.WeightShare(line.Weight);

    // Периметр: ближайшая ось стены новой линии. Комната ось стены не носит.
    // Счёт и оба зазора — по уже построенной линии, без близости и помещений пары.
    // До сдвига (склейка в помещение) зазор не пишется: его меряет следующий шаг.
    private static DimLine Measured(DimLine line, IReadOnlyList<RoomHoleGridReach.Axis> walls, DimensionReferenceCounter? references)
    {
        DimLine bare = line with { WallAxes = null };
        DimLine placed = line.IsPerimeter ? bare.WithWallAxis(walls) : bare;
        return references is null ? placed : references.Scored(placed.WithWallAxisGap(walls));
    }

    // Направление — биссектриса. Отрезок прежней оси переносится в этот базис, положение середины сохраняется.
    // target — новая ось в базисе рамы, нормаль сдвига берётся с её стороны.
    // Помещения, хорды и Id — уникальные обеих; коэффициент веса — среднее двух. Замеры оси ставит Measured.
    private static DimLine Build(MergeFrame pair, RoomLineCornerJoin.AxisSpan target)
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
            WeightShare = (ShareOf(frame) + ShareOf(item)) / 2,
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
