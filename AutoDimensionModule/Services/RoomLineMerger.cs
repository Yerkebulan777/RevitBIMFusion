using System.Globalization;
using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineMerger
{
    // Иначе пара с широким Δperp или along-gap не попадёт в кандидаты.
    private static double MergeEnvelopeFt => UnitManager.MmToFoot(Math.Max(
        DimensionThresholds.CollinearGapMm,
        DimensionThresholds.MaxMergePerpMm) + 1);

    // alongGapMm / perpMm — явные лимиты вызывающего (07: ContourCollinearPerpMm оба; 09: CollinearGapMm + SmallRoomCollinearPerpMm).
    // Стены зазора и свои стены — context: ось склейки не дальше OwnWallMaxMm от своих стен.
    // smallRoom (09, торцы): попутные нормали — perpMm, встречные — perpMm/2, и склейка сразу получает счёт:
    // встречные читают проигравшего по счёту. Иначе (07) встречные не склеиваются, счёта нет.
    public static List<DimLine> MergeInsideRoom(
        IReadOnlyList<DimLine> roomLines,
        DimLineContext context,
        double alongGapMm,
        double perpMm,
        bool smallRoom = false)
    {
        (List<DimLine> visibleLines, List<DimLine> invisibleLines) = SeparateInvisible(roomLines);
        // +1 мм: сосед, чьи целые мм ровно на пороге, иначе вне конверта. Конверт — больший из порогов.
        List<DimLine> localMerged = MergeFixedPoint(
            visibleLines,
            context.TraceIds,
            UnitManager.MmToFoot(Math.Max(alongGapMm, perpMm) + 1),
            (left, right) => TryMergeInside(left, right, context, alongGapMm, perpMm, smallRoom));
        localMerged.AddRange(invisibleLines);
        return localMerged;
    }

    // 10: все пары в одной очереди с общими допусками и минимумами счёта. Invisible в проход не входит.
    public static List<DimLine> Merge(IReadOnlyList<DimLine> rawLines, DimLineContext context)
    {
        (List<DimLine> visible, List<DimLine> invisible) = SeparateInvisible(rawLines);
        List<DimLine> merged = Greedy(
            visible.Select(context.Fresh),
            MergeEnvelopeFt,
            (left, right, shift) => TryJoin(left, right, context.GapWalls, context.Own, shift),
            context);
        return [.. merged, .. invisible.Select(line => line.WithWallAxisGap(context.GapWalls))];
    }

    // Очередь — большая изопериметрическая площадь первыми (средняя по помещениям, нет помещений — 0); при равной площади — менее плотные. Дальше порядок входа.
    // Голова пробует всех соседей и берёт склейку с большим охватом —
    // сколько других её допустимых соседей склейка ещё возьмёт; так склейка не отрезает соседей, которых голова взяла бы сама.
    // Равный охват — больший счёт склейки (DimLineScore склейки + DimPairScore пары). Склейка встаёт в конец очереди. Нет пары — линия остаётся, её ещё может взять другая.
    // Плотные входят в проход наравне; плотность — коэффициент d счёта (0 или 1), отдельного отказа нет.
    // pair — правила пары и оси, склейка без замеров; замеры и счёт склейки — Measure в проходе. Охват (Reach) только спрашивает pair: склейка не меряется и не считается.
    // Счёт: линия ≥ MergeLineMinScore, пара ≥ MergePairMinScore, сумма ≥ MergeMinScore. В options попадают только прошедшие.
    // Лог: у каждой головы — выбор и другие допустимые склейки. Отказ стены — в строке, затем каждый perp/along с номером линии.
    private static List<DimLine> Greedy(IEnumerable<DimLine> scored, double padFt, Func<DimLine, DimLine, bool, Join> pair, DimLineContext context)
    {
        const string style = DimLineStyles.CrossMerge;
        List<DimLine> lines = [.. QueueOrder(scored)];
        var alive = new List<bool>(lines.Count);
        var index = new PlanXyIndex(padFt);
        var faceUsage = new FaceUsage();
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
        var dimensionLines = new List<PairTextPacking.Segment>();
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
                    Join attempt = pair(lines[head], lines[candidate], shift);
                    if (attempt.Line is not null)
                    {
                        CollectDimLineBoundary(lines, alive, head, candidate, dimensionLines);
                    }

                    (Join join, DimPairScore pairScore) = Evaluate(
                        attempt, lines[head], lines[candidate], context, faceUsage, packing, dimensionLines);
                    if (join.Line is DimLine joined)
                    {
                        options.Add(new JoinOption(candidate, joined, join.Kind, 0, pairScore, join.Oppose));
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
                    DimLine h = lines[head];
                    DimLineJournal.Note(style, "#" + h.TraceId + " stay " + near.Count + " near "
                        + DimLineLogText.Pose(h.Direction, h.ShiftNormal, h.AlongMin, h.AlongMax, h.PerpOffset) + MissText(misses));
                }

                continue;
            }

            int partner = best.Partner;
            DimLine merged = best.Line with { TraceId = context.TraceIds.Next(lines[head].TraceId, lines[partner].TraceId) };
            alive[head] = false;
            alive[partner] = false;
            faceUsage.Remove(lines[head].ReferenceFaces);
            faceUsage.Remove(lines[partner].ReferenceFaces);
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
            DimLineJournal.Note(style, "no candidates in envelope " + string.Join(" ", lonely));
        }

        return [.. lines.Where((_, i) => alive[i])];

        void Enlist(int i)
        {
            index.Add(i, RoomLineCornerJoin.PaddedEnvelope(lines[i].Span, padFt));
            faceUsage.Add(lines[i].ReferenceFaces);
            queue.Enqueue(i);
        }
    }

    private static (Join Join, DimPairScore Pair) Evaluate(
        Join join,
        DimLine left,
        DimLine right,
        DimLineContext context,
        FaceUsage faceUsage,
        PairTextPacking packing,
        IReadOnlyList<PairTextPacking.Segment> dimensionLines)
    {
        join = Measure(join, context);
        if (join.Line is not DimLine joined)
        {
            return (join, default);
        }

        IReadOnlyList<PlanWallAxes.Axis> walls = context.GapWalls;
        // Свой ящик стены давал ложный f = 0; жёсткие стеновые правила уже проверили полные стены.
        PairTextPacking.Result text = context.References.Packing(joined, packing, PackingBoundary(walls, joined.BoundaryRawIds), dimensionLines);
        DimPairScore pairScore = PairScore(left, right) with
        {
            DensityRows = text.DensityRows,
            WallBuffer = text.WallBuffer,
            OwnWall = RoomMergePair.OwnWallScore(joined, context.Own),
        };
        // Бонусы l, h и u — только если линия сама проходит минимум: иначе ScoreMiss откажет по line-score раньше.
        if (joined.Score!.Value.Total >= DimensionThresholds.MergeLineMinScore)
        {
            double lengthMm = UnitManager.FootToWholeMm(joined.Length);
            pairScore = pairScore with
            {
                Length = DimPairScore.LengthShare(lengthMm),
                Proportion = DimPairScore.ProportionShare(lengthMm, joined.TransverseSpanMm(walls)),
                Unique = faceUsage.UniqueShare(joined.ReferenceFaces, left.ReferenceFaces, right.ReferenceFaces),
            };
        }

        return ScoreMiss(joined.Score!.Value, pairScore, DimensionThresholds.MergeMinScore) is string why
            ? (Join.Miss(why + " " + PackingText(text)), default)
            : (join, pairScore);
    }

    private static void CollectDimLineBoundary(IReadOnlyList<DimLine> lines, IReadOnlyList<bool> alive, int left, int right, List<PairTextPacking.Segment> boundary)
    {
        boundary.Clear();
        for (int i = 0; i < lines.Count; i++)
        {
            if (!alive[i] || i == left || i == right)
            {
                continue;
            }

            DimLine line = lines[i];
            XYZ start = RoomLineCornerJoin.PointAt(line.Span, line.AlongMin);
            XYZ end = RoomLineCornerJoin.PointAt(line.Span, line.AlongMax);
            boundary.Add(new(new(start.X, start.Y), new(end.X, end.Y), line.TraceId));
        }
    }

    private static string PackingText(PairTextPacking.Result text)
    {
        PairTextPacking.BufferSpace space = text.Space;
        string obstacle = space.Obstacle is PairTextPacking.Segment segment
            ? (segment.DimLineId == 0 ? "boundary " : "dimline #" + segment.DimLineId + " ")
                + PackingPoint(segment.Start) + ".." + PackingPoint(segment.End)
            : "none";
        return "packing rows " + text.Rows + " depth " + PackingDistance(space.DepthFt)
            + " height " + PackingDistance(space.HeightFt) + " gap " + PackingDistance(space.GapFt) + " " + obstacle;
    }

    private static string PackingPoint(TextLayout.LabelPoint point)
        => PackingDistance(point.X) + "," + PackingDistance(point.Y);

    private static string PackingDistance(double feet)
        => double.IsPositiveInfinity(feet) ? "max" : UnitManager.FootToWholeMm(feet).ToString(CultureInfo.InvariantCulture);

    internal static IEnumerable<DimLine> QueueOrder(IEnumerable<DimLine> scored)
        => scored
            .OrderByDescending(static line => line.MeanIsoperimetricAreaFtSq() ?? 0)
            .ThenByDescending(static line => line.Score!.Value.DensityStepMm);

    // Линия и пара любой склейки на 10 проходят свои минимумы отдельно; затем сумма — minScore.
    // Ровно порог берётся. Охват (Reach) счёт не перепроверяет: соседи прошли правило как пара с головой.
    internal static string? ScoreMiss(DimLineScore line, DimPairScore pair, double minScore)
    {
        double lineMin = DimensionThresholds.MergeLineMinScore;
        if (line.Total < lineMin)
        {
            return "line-score " + DimLineScore.Format(line.Total) + "<" + DimLineScore.Format(lineMin) + " " + line.Factors();
        }

        double pairMin = DimensionThresholds.MergePairMinScore;
        if (pair.Total < pairMin)
        {
            return "pair-score " + DimLineScore.Format(pair.Total) + "<" + DimLineScore.Format(pairMin) + " " + pair.Factors();
        }

        return line.Total + pair.Total < minScore
            ? "score " + DimLineScore.Format(line.Total + pair.Total) + "<" + DimLineScore.Format(minScore) + " " + line.Factors() + " " + pair.Factors()
            : null;
    }

    // Line — склейка со счётом, Kind — её вид для лога: nest (вложение), join (продолжение), merge (слияние).
    // null — пара не склеилась, Why — первое нарушенное правило с числами в мм. Пусто — не параллельны: это не пара, в лог не идёт.
    private readonly record struct Join(DimLine? Line, string Kind, string Why, string? Oppose = null)
    {
        public static Join Miss(string why) => new(null, string.Empty, why);
    }

    // Коэффициенты пары по геометрии, весу и граням родителей; бонусы склейки (l h u t f) добавляет вызывающий.
    private static DimPairScore PairScore(DimLine left, DimLine right)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        double gapMm = UnitManager.FootToWholeMm(Math.Abs(pair.ItemPerpOffset - pair.Frame.PerpOffset));
        double rooms = DimPairScore.RoomsShare(left.Rooms.Count > 0, right.Rooms.Count > 0, SharesRoom(left, right));
        double shift = DimPairScore.ShiftShare(left.ShiftOpposes(right));
        double weight = DimPairScore.WeightShare(left.Weight, right.Weight);
        return DimPairScore.Of(gapMm, rooms, shift, weight) with
        {
            Overlap = DimPairScore.OverlapShare(pair.AlongOverlap, pair.ItemLength),
            Collinearity = DimPairScore.CollinearityShare(gapMm, UnitManager.FootToWholeMm(-pair.AlongOverlap)),
            SharedFaces = DimPairScore.SharedFacesShare(left.ReferenceFaces, right.ReferenceFaces),
        };
    }

    // Line — склейка со своими замерами и счётом линии. Pair — счёт пары, только для выбора и лога. Total — счёт склейки.
    // Reach — сколько ещё соседей головы эта склейка возьмёт.
    private readonly record struct JoinOption(int Partner, DimLine Line, string Kind, int Reach, DimPairScore Pair, string? Oppose = null)
    {
        public double Total => Line.Score!.Value.Total + Pair.Total;
    }

    // Больший охват, затем больший счёт; в допуске от максимума — сосед с нормалью вверх/влево, затем меньший TraceId. Охват пишется в options для лога.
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
                    || DimLine.CompareTieBreak(lines[have.Partner], lines[option.Partner]) > 0))
            {
                best = option;
            }
        }

        return best;
    }

    // Запасная граница для запаса текста: ящики стен по осям и полутолщине.
    // Исключение своих Id обязательно: грань своего ящика спереди на полутолщине —
    // ложный f = 0, линия стоит на этой стене. Чужие стены не исключаем никогда.
    private static PairTextPacking.Segment[] PackingBoundary(IReadOnlyList<PlanWallAxes.Axis> walls, HashSet<long> excludeIds)
    {
        var boundary = new List<PairTextPacking.Segment>(walls.Count * 4);
        foreach (PlanWallAxes.Axis wall in walls)
        {
            if (excludeIds.Contains(wall.HostId))
            {
                continue;
            }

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

    private static readonly string[] GapPrefixes = ["perp ", "along ", "par "];

    // Слева от gap — правило (стена, счёт). Справа — пара просто далеко: perp/along/par, факт>порог.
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
            if (GapPrefixes.Any(prefix => why.StartsWith(prefix, StringComparison.Ordinal)))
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

    // 07 и торцы 09: до неподвижной точки, idx поглощает кандидатов с other > last. null — пара не склеивается.
    private static List<DimLine> MergeFixedPoint(
        IReadOnlyList<DimLine> rawLines,
        TraceIds traceIds,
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
                    lines[idx] = merged with { TraceId = traceIds.Next(lines[idx].TraceId, lines[other].TraceId) };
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


    // Общий Δperp: по весу, добавка за помещения, встречные нормали делят на 2.
    private static double MergePerpLimit(MergeFrame pair)
    {
        double perpMm = BoundaryWeightExtensions.MergePerpGapMm(pair.Frame.Weight, pair.Item.Weight);
        if (SharesRoom(pair.Frame, pair.Item) || (pair.Frame.Rooms.Count == 0 && pair.Item.Rooms.Count == 0))
        {
            perpMm += DimensionThresholds.SameRoomMergePerpExtraMm;
        }

        return pair.ByShift(perpMm);
    }

    // null — оба зазора в пороге (вдоль — CollinearGapMm). Иначе первое нарушенное: поперёк, затем вдоль.
    private static string? GapMiss(MergeFrame pair, double perpMm)
    {
        double gapMm = DimensionThresholds.CollinearGapMm;
        if (!pair.ParallelWithin(perpMm))
        {
            return "perp " + DimLineLogText.WholeMm(Math.Abs(pair.ItemPerpOffset - pair.Frame.PerpOffset)) + ">" + DimLineLogText.Mm(perpMm);
        }

        return pair.AlongConnected(UnitManager.MmToFoot(gapMm))
            ? null
            : "along " + DimLineLogText.WholeMm(Math.Abs(Math.Max(pair.ItemAlongMin - pair.Frame.AlongMax, pair.Frame.AlongMin - pair.ItemAlongMax))) + ">" + DimLineLogText.Mm(gapMm);
    }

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

    // Ось — крайняя по нормали сдвига; встречные (09) — ось проигравшего по счёту. Вес — меньший приоритет (большее значение). HostId и причина — у этой линии.
    private static DimLine? TryMergeInside(
        DimLine left,
        DimLine right,
        DimLineContext context,
        double alongGapMm,
        double perpMm,
        bool smallRoom)
    {
        IReadOnlyList<PlanWallAxes.Axis> walls = context.GapWalls;
        MergeFrame pair = MergeFrame.Of(left, right);
        bool perpOk = smallRoom ? pair.ParallelWithinByShift(perpMm) : pair.SameShiftWithin(perpMm);
        if (!perpOk || !pair.AlongConnected(UnitManager.MmToFoot(alongGapMm)))
        {
            return null;
        }

        // Ось этапа и стеновые правила — RoomMergePair (те же, что у 10).
        RoomLineCornerJoin.AxisSpan preferred = RoomMergePair.PreferredInside(pair);
        (RoomLineCornerJoin.AxisSpan? walled, _, _) = RoomMergePair.WallRuledAxis(
            pair, preferred, walls, context.Own, allowShift: true);
        if (walled is not RoomLineCornerJoin.AxisSpan chosen)
        {
            return null;
        }

        // Новая линия берёт нормаль оси этапа (у встречных — проигравшего). Ось, которую дала стена или AxisOnLine, строится в нормали рамы: переворачиваем, позиция та же.
        RoomLineCornerJoin.AxisSpan axis = chosen.ShiftNormal.DotProduct(preferred.ShiftNormal) < 0 ? chosen.Reversed : chosen;

        DimLine source = pair.Frame.Weight >= pair.Item.Weight ? pair.Frame : pair.Item;
        DimLine merged = Placed(Build(pair, axis) with
        {
            Weight = source.Weight,
            HostId = source.HostId,
            WeightWhy = source.WeightWhy,
        }, walls);
        return smallRoom ? context.References.Scored(merged) : merged;
    }

    // Все пары проходят общий поперечный допуск и минимумы счёта; близкие оси получают бонус v.
    // Стены — BlockingParallelWall и OwnWallMaxMm. Вдоль: короткая внутри длинной с выступом торца ≤ CollinearGapMm — вложение,
    // стык без перекрытия — продолжение, перекрытие с большим выступом — слияние. Поперечный сдвиг — AxisPerp.
    // На одной оси положение то же. Правила оси (стены) — у этой оси. Первое нарушенное — в Why.
    // Склейка без замеров: замеры и счёт — Measure; общий счёт пары — ScoreMiss в проходе.
    private static Join TryJoin(DimLine left, DimLine right, IReadOnlyList<PlanWallAxes.Axis> walls, ILookup<long, PlanWallAxes.Axis> own, bool shift)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        if (!VectorHelper.IsParallel(pair.Frame.Direction, pair.Item.Direction))
        {
            double cos = Math.Min(1, Math.Abs(pair.Frame.Direction.DotProduct(pair.Item.Direction)));
            return Join.Miss("par " + (Math.Acos(cos) * 180 / Math.PI).ToString("0.#", CultureInfo.InvariantCulture) + "deg");
        }

        if (GapMiss(pair, MergePerpLimit(pair)) is string pairMiss)
        {
            return Join.Miss(pairMiss);
        }

        bool nested = pair.CoversItem(DimensionThresholds.CollinearGapMm);
        bool merge = !nested && pair.ItemAlongMax > pair.Frame.AlongMin && pair.ItemAlongMin < pair.Frame.AlongMax;
        string kind = nested ? "nest" : merge ? "merge" : "join";
        return TryBuildAwayFromWall(pair, walls, own, kind, shift);
    }

    // Встречные: приоритет вверх/влево при достаточной глубине; иначе больший WallAxisGapMm, равенство — нормаль рамы.
    // Коллинеарные в пределах RoomMergePair.CollinearSameLineMm: ось не сдвигается, свои стены и пол до стены не применяются.
    private static Join TryBuildAwayFromWall(
        MergeFrame pair,
        IReadOnlyList<PlanWallAxes.Axis> walls,
        ILookup<long, PlanWallAxes.Axis> own,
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

        int wallGapMm = PlanWallAxes.AxisGapMm(axis, walls);
        string? oppose = null;
        if (pair.Item.ShiftOpposes(pair.Frame))
        {
            int backGapMm = PlanWallAxes.AxisGapMm(axis.Reversed, walls);
            int byDirection = DimLine.CompareShiftDirection(pair.Frame, pair.Item);
            int preferredGapMm = byDirection > 0 ? backGapMm : wallGapMm;
            bool priority = byDirection != 0 && preferredGapMm >= DimensionThresholds.MergePreferredNormalMinDepthMm;
            if (priority ? byDirection > 0 : backGapMm > wallGapMm)
            {
                oppose = OpposeNote(axis.ShiftNormal, wallGapMm, axis.Reversed.ShiftNormal, backGapMm, priority ? " priority-> " : "<");
                axis = axis.Reversed;
            }
            else
            {
                oppose = OpposeNote(axis.Reversed.ShiftNormal, backGapMm, axis.ShiftNormal, wallGapMm, priority ? " priority-> " : "<=");
            }
        }

        return new Join(Build(pair, axis, oppose), kind, string.Empty, oppose);
    }

    private static string OpposeNote(XYZ loser, int loserGap, XYZ winner, int winnerGap, string cmp)
        => DimLineLogText.NormalLabel(loser) + ":" + FormatGap(loserGap) + cmp + DimLineLogText.NormalLabel(winner) + ":" + FormatGap(winnerGap);

    private static string FormatGap(int gapMm) => gapMm == int.MaxValue ? "max" : gapMm.ToString();

    // Замеры и счёт склейки: ось стены, затем полный замер (снятие стен, вес, зазоры, DimLineScore) — без близости, помещений и стены между линиями пары.
    private static Join Measure(Join join, DimLineContext context)
        => join.Line is DimLine built ? join with { Line = context.Fresh(Placed(built, context.GapWalls)) } : join;

    // Периметр: ближайшая ось стены новой линии. Комната ось стены не носит.
    // До сдвига (склейка в помещение) зазор не пишется: его меряет следующий шаг.
    private static DimLine Placed(DimLine line, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        DimLine bare = line with { WallAxes = null };
        return line.IsPerimeter ? bare.WithWallAxis(walls) : bare;
    }

    // Направление — биссектриса. Отрезок прежней оси переносится в этот базис, положение середины сохраняется.
    // target — новая ось в базисе рамы, нормаль сдвига берётся с её стороны.
    // Помещения, хорды и Id — уникальные обеих. Ось стены ставит Placed.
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
            EnteredRooms = DimLine.UnionEnteredRooms(frame, item),
            DimensionElementIds = DimLine.UnionDimensionElementIds(lines),
            Chords = DistinctChords(frame.Chords, item.Chords),
            OwnBoundaryElementIds = own,
            Adopted = adopted,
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
