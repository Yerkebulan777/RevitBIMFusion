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

    // alongGapMm / perpMm — явные лимиты вызывающего (08: ContourCollinearPerpMm оба; 10: CollinearGapMm + SmallRoomCollinearPerpMm).
    // Стены зазора и свои стены — context: ось склейки не дальше OwnWallMaxMm от своих стен.
    // smallRoom (10, торцы): попутные нормали — perpMm, встречные — perpMm/2, и склейка сразу получает счёт:
    // встречные читают проигравшего по счёту. Иначе (08) встречные не склеиваются, счёта нет.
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

    // 11: все пары в одной очереди с общими допусками и минимумами счёта. Invisible в проход не входит.
    public static List<DimLine> Merge(IReadOnlyList<DimLine> rawLines, DimLineContext context)
    {
        (List<DimLine> visible, List<DimLine> invisible) = SeparateInvisible(rawLines);
        List<DimLine> merged = Greedy(
            visible.Select(context.Fresh),
            MergeEnvelopeFt,
            context);
        return [.. merged, .. invisible.Select(line => line.WithWallAxisGap(context.GapWalls))];
    }

    // Очередь — большая изопериметрическая площадь первыми (средняя по помещениям, нет помещений — 0); при равной площади — менее плотные. Дальше порядок входа.
    // Голова сравнивает полный счёт допустимых осей и соседей, включая ReachShare. Склейка встаёт в конец очереди.
    // Плотные входят в проход наравне; плотность — коэффициент d счёта (0 или 1), отдельного отказа нет.
    // TryJoin проверяет геометрию и стены без замеров; Reach использует только эту проверку.
    // Каждый счёт проходит свой минимум: линия, исходная пара, результат; затем проверяется общая сумма.
    // Лог: у каждой головы — выбор и другие допустимые склейки. Отказ стены — в строке, затем каждый perp/along с номером линии.
    private static List<DimLine> Greedy(IEnumerable<DimLine> scored, double padFt, DimLineContext context)
    {
        const string style = DimLineStyles.CrossMerge;
        DimLineJournal.Note(style, "Коэффициенты (больше — лучше): линия w=стены (среднее g=зазор вперёд и o=близость к своей стене) a=площадь c=центр d=плотность k=коллизии; "
            + "пара Rooms=комнаты Overlap=перекрытие Shift=нормали Proximity=близость Collinearity=коллинеарность Common=общие опоры, max(faces=доля общих граней, bonus=общие элементы W/(W+1); W=сумма(n-1), n=живые параллельные линии) WallBetween=стены между (+1 нет, 0, -1 перекрытие больше порога) Unique=уникальность граней результата (доля, нет уникальных — 0); "
            + "результат Proportion=золотое сечение просвета Length=длина DensityRows=ряды (вне суммы) TextMargin=запас текста; ReachShare=охват");
        List<DimLine> lines = [.. QueueOrder(scored)];
        var alive = new List<bool>(lines.Count);
        var index = new PlanXyIndex(padFt);
        var faceUsage = new FaceUsage();
        var supportUsage = new SupportUsage();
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
                    bool boundaryCollected = false;
                    DimPairScore pairScore = default;
                    ParentText? parents = null;
                    foreach (Join attempt in TryJoin(lines[head], lines[candidate], context.GapWalls, context.Own, shift))
                    {
                        if (!boundaryCollected && attempt.Line is not null)
                        {
                            pairScore = PairScore(lines[head], lines[candidate], context.GapWalls, supportUsage);
                            // Даже все уникальные грани не компенсируют недобор пары; оси и текст мерять незачем.
                            DimPairScore bestPair = pairScore with { Unique = 1 };
                            if (bestPair.Total < DimensionThresholds.MergePairMinScore)
                            {
                                misses.Add("#" + lines[candidate].TraceId + " pair-score upper-bound "
                                    + DimLineScore.Format(bestPair.Total) + "<" + DimLineScore.Format(DimensionThresholds.MergePairMinScore)
                                    + " " + bestPair.Factors());
                                break;
                            }

                            CollectDimLineBoundary(lines, alive, head, candidate, dimensionLines);
                            boundaryCollected = true;
                        }

                        Join join = Evaluate(
                            attempt, lines[head], lines[candidate], pairScore, context, faceUsage, packing, dimensionLines, ref parents, out DimPairScore attemptPair);
                        if (join.Line is DimLine joined)
                        {
                            options.Add(new JoinOption(candidate, joined, join.Kind, 0, attemptPair, join.Oppose));
                        }
                        else if (join.Why.Length > 0)
                        {
                            misses.Add("#" + lines[candidate].TraceId + " " + join.Why);
                        }
                    }
                }

                found = Best(options, lines, context, shift);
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
            DimLine merged = best.Line with
            {
                TraceId = context.TraceIds.Next(lines[head].TraceId, lines[partner].TraceId),
                Score = best.Score.WithoutResult(),
            };
            alive[head] = false;
            alive[partner] = false;
            faceUsage.Remove(lines[head].ReferenceFaces);
            faceUsage.Remove(lines[partner].ReferenceFaces);
            supportUsage.Remove(lines[head]);
            supportUsage.Remove(lines[partner]);
            index.Remove(head);
            index.Remove(partner);
            lines.Add(merged);
            alive.Add(true);
            Enlist(lines.Count - 1);
            DimLineJournal.Note(style, "#" + lines[head].TraceId + "+#" + lines[partner].TraceId
                + "→#" + merged.TraceId + " " + best.Kind
                + (best.Oppose is { Length: > 0 } opp ? " oppose=" + opp : string.Empty)
                + " reach " + ReachText(best.Reach) + " score " + DimLineScore.Format(best.Total)
                + " (" + best.Score + " + " + best.Pair + " + " + best.Score.ResultText() + " ReachShare=" + DimLineScore.Format(best.ReachShare) + ")"
                + AlternativesText(options, partner, lines) + MissText(misses));
        }

        if (lonely.Count > 0)
        {
            DimLineJournal.Note(style, "no candidates in envelope " + string.Join(" ", lonely));
        }

        if (DimLineJournal.IsDebugEnabled(DimStep.Analysis))
        {
            for (int i = 0; i < lines.Count; i++)
            {
                if (alive[i])
                {
                    CollectDimLineBoundary(lines, alive, i, i, dimensionLines);
                    PairTextPacking.Result text = context.References.Packing(lines[i], packing, PackingBoundary(context.GapWalls, lines[i].BoundaryRawIds), dimensionLines, includeForecast: true);
                    lines[i] = lines[i] with { TextForecast = text.Forecast };
                }
            }
        }

        return [.. lines.Where((_, i) => alive[i])];

        void Enlist(int i)
        {
            index.Add(i, RoomLineCornerJoin.PaddedEnvelope(lines[i].Span, padFt));
            faceUsage.Add(lines[i].ReferenceFaces);
            supportUsage.Add(lines[i]);
            queue.Enqueue(i);
        }
    }

    private static Join Evaluate(
        Join join,
        DimLine left,
        DimLine right,
        DimPairScore pairScore,
        DimLineContext context,
        FaceUsage faceUsage,
        PairTextPacking packing,
        IReadOnlyList<PairTextPacking.Segment> dimensionLines,
        ref ParentText? parents,
        out DimPairScore scoredPair)
    {
        scoredPair = pairScore;
        join = Measure(join, context);
        if (join.Line is not DimLine joined)
        {
            return join;
        }

        IReadOnlyList<PlanWallAxes.Axis> walls = context.GapWalls;
        // Свой ящик стены давал ложный TextMargin = 0; жёсткие стеновые правила уже проверили полные стены.
        // Родители — при тех же препятствиях, что склейка: стена партнёра не теснит родителя. Запас сравнивается с худшим из них.
        // Попытки одной пары дают те же Id (направление и объединение Id общие), поэтому родители меряются один раз на кандидата.
        HashSet<long> ids = joined.BoundaryRawIds;
        if (parents is not ParentText cached || !cached.Ids.SetEquals(ids))
        {
            PairTextPacking.Segment[] fresh = PackingBoundary(walls, ids);
            cached = new ParentText(ids, fresh,
                context.References.Packing(left, packing, fresh, dimensionLines),
                context.References.Packing(right, packing, fresh, dimensionLines));
            parents = cached;
        }

        PairTextPacking.Segment[] boundary = cached.Boundary;
        PairTextPacking.Result text = context.References.Packing(joined, packing, boundary, dimensionLines);
        PairTextPacking.Result leftText = cached.Left;
        PairTextPacking.Result rightText = cached.Right;
        DimLineScore mergeScore = joined.Score!.Value.WithText(text.DensityRows, PairTextPacking.MarginShare(text, leftText, rightText));
        // Бонусы l, h и u — только если линия сама проходит минимум: иначе ScoreMiss откажет по line-score раньше.
        // Unique — по граням результата в этой позиции оси; оба родителя из учёта исключены.
        scoredPair = pairScore with { Unique = faceUsage.UniqueShare(joined.ReferenceFaces, left.ReferenceFaces, right.ReferenceFaces) };
        if (joined.Score!.Value.Total >= DimensionThresholds.MergeLineMinScore)
        {
            mergeScore = mergeScore.WithGeometry(
                UnitManager.FootToWholeMm(joined.Length),
                PlanWallAxes.AxisMeanGapMm(joined.Span, walls),
                PlanWallAxes.AxisMeanGapMm(joined.Span.Reversed, walls));
        }

        return ScoreMiss(mergeScore, scoredPair, DimensionThresholds.MergeMinScore) is string why
            ? Join.Miss(why.StartsWith("line-score", StringComparison.Ordinal) || why.StartsWith("pair-score", StringComparison.Ordinal)
                ? why
                : why + " " + PackingText(text) + " parents gap " + GapText(leftText) + "/" + GapText(rightText))
            : join with { Line = joined with { Score = mergeScore } };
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

    private static string GapText(PairTextPacking.Result text)
        => text.Rows == 0 ? "-" : PackingDistance(double.IsPositiveInfinity(text.Space.DepthFt) ? double.PositiveInfinity : text.Space.GapFt);

    private static string PackingPoint(TextLayout.LabelPoint point)
        => PackingDistance(point.X) + "," + PackingDistance(point.Y);

    private static string PackingDistance(double feet)
        => double.IsPositiveInfinity(feet) ? "max" : UnitManager.FootToWholeMm(feet).ToString(CultureInfo.InvariantCulture);

    internal static IEnumerable<DimLine> QueueOrder(IEnumerable<DimLine> scored)
        => scored
            .OrderByDescending(static line => line.MeanIsoperimetricAreaFtSq() ?? 0)
            .ThenByDescending(static line => line.Score!.Value.DensityStepMm);

    // Каждый счёт проходит собственный минимум, без компенсации другими счетами.
    // Ровно порог берётся. Охват (Reach) счёт не перепроверяет: соседи прошли правило как пара с головой.
    internal static string? ScoreMiss(DimLineScore line, DimPairScore pair, double minScore)
    {
        double lineMin = DimensionThresholds.MergeLineMinScore;
        double baseTotal = line.WithoutResult().Total;
        if (baseTotal < lineMin)
        {
            return "line-score " + DimLineScore.Format(baseTotal) + "<" + DimLineScore.Format(lineMin) + " " + line.Factors();
        }

        double pairMin = DimensionThresholds.MergePairMinScore;
        double pairTotal = pair.Total;
        if (pairTotal < pairMin)
        {
            return "pair-score " + DimLineScore.Format(pairTotal) + "<" + DimLineScore.Format(pairMin) + " " + pair.Factors();
        }

        double mergeMin = DimensionThresholds.MergeResultMinScore;
        double result = line.TextMargin + line.Proportion + line.Length;
        if (result < mergeMin)
        {
            return "merge-score " + DimLineScore.Format(result) + "<" + DimLineScore.Format(mergeMin) + " " + line.ResultFactors();
        }

        return line.Total + pairTotal < minScore
            ? "score " + DimLineScore.Format(line.Total + pairTotal) + "<" + DimLineScore.Format(minScore) + " " + line.Factors() + " " + pair.Factors() + " " + line.ResultFactors()
            : null;
    }

    // Line — склейка со счётом, Kind — её вид для лога: nest (вложение), join (продолжение), merge (слияние).
    // null — пара не склеилась, Why — первое нарушенное правило с числами в мм. Пусто — не параллельны: это не пара, в лог не идёт.
    private readonly record struct Join(DimLine? Line, string Kind, string Why, string? Oppose = null)
    {
        public static Join Miss(string why) => new(null, string.Empty, why);
    }

    // Запасная граница пары (без своих стен Ids) и раскладка родителей при ней — общие для попыток одного кандидата.
    private readonly record struct ParentText(HashSet<long> Ids, PairTextPacking.Segment[] Boundary, PairTextPacking.Result Left, PairTextPacking.Result Right);

    // Родители и стены одни для всех позиций новой оси.
    private static DimPairScore PairScore(DimLine left, DimLine right, IReadOnlyList<PlanWallAxes.Axis> walls, SupportUsage supportUsage)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        double gapMm = UnitManager.FootToWholeMm(Math.Abs(pair.ItemPerpOffset - pair.Frame.PerpOffset));
        double rooms = DimPairScore.RoomsShare(left.Rooms.Count > 0, right.Rooms.Count > 0, SharesRoom(left, right));
        double shift = DimPairScore.ShiftShare(left.ShiftOpposes(right));
        (double supportShare, string supportDetails) = supportUsage.Shared(left, right);
        double facesShare = DimPairScore.SharedFacesShare(left.ReferenceFaces, right.ReferenceFaces);
        return DimPairScore.Of(gapMm, rooms, shift) with
        {
            Overlap = DimPairScore.OverlapShare(pair.AlongOverlap, pair.ItemLength),
            Collinearity = DimPairScore.CollinearityShare(gapMm, UnitManager.FootToWholeMm(-pair.AlongOverlap)),
            Common = DimPairScore.CommonShare(facesShare, supportShare),
            CommonDetails = "faces=" + DimLineScore.Format(facesShare) + " bonus=" + DimLineScore.Format(supportShare) + " " + supportDetails,
            WallBetween = PlanWallAxes.WallBetweenShare(pair.Frame.Span, pair.ItemSpan, walls),
        };
    }

    // Pair — исходные линии; Line.Score — результат в выбранной позиции (с коэффициентами склейки).
    // Reach — сколько ещё соседей головы эта склейка возьмёт.
    private readonly record struct JoinOption(int Partner, DimLine Line, string Kind, int Reach, DimPairScore Pair, string? Oppose = null)
    {
        public DimLineScore Score => Line.Score!.Value;

        public double ReachShare => Reach / 5.0;

        public double Total => Score.Total + Pair.Total + ReachShare;
    }

    // Сначала полный счёт осей каждой пары; в допуске от максимума — первая ось, затем меньший TraceId соседа.
    private static JoinOption? Best(
        List<JoinOption> options,
        List<DimLine> lines,
        DimLineContext context,
        bool shift)
    {
        int[] partners = [.. options.Select(static option => option.Partner).Distinct()];
        for (int i = 0; i < options.Count; i++)
        {
            JoinOption option = options[i];
            int reach = Reach(option, partners, lines, context, shift);
            options[i] = option with { Reach = reach };
        }

        List<JoinOption> chosen = [];
        foreach (IGrouping<int, JoinOption> positions in options.GroupBy(static option => option.Partner))
        {
            double maximum = positions.Max(static option => option.Total);
            chosen.Add(positions.First(option => maximum - option.Total <= 1e-9));
        }

        options.Clear();
        options.AddRange(chosen);
        double maxScore = options.Count == 0 ? double.NegativeInfinity : options.Max(static option => option.Total);
        JoinOption? best = null;
        foreach (JoinOption option in options)
        {
            if (maxScore - option.Total <= 1e-9
                && (best is not JoinOption have
                    || lines[option.Partner].TraceId < lines[have.Partner].TraceId))
            {
                best = option;
            }
        }

        return best;
    }

    // Запасная граница для запаса текста: ящики стен по осям и полутолщине.
    // Исключение своих Id обязательно: грань своего ящика спереди на полутолщине —
    // ложный TextMargin = 0, линия стоит на этой стене. Чужие стены не исключаем никогда.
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
        IReadOnlyList<int> partners,
        List<DimLine> lines,
        DimLineContext context,
        bool shift)
    {
        int reach = 0;
        foreach (int partner in partners)
        {
            if (partner != option.Partner
                && TryJoin(option.Line, lines[partner], context.GapWalls, context.Own, shift).Any(static join => join.Line is not null))
            {
                reach++;
                if (reach == 5)
                {
                    break;
                }
            }
        }

        return reach;
    }

    private static string ReachText(int reach) => reach >= 5 ? "5+" : reach.ToString(CultureInfo.InvariantCulture);

    private static string AlternativesText(List<JoinOption> options, int partner, List<DimLine> lines)
    {
        string[] alternatives = [.. options
            .Where(option => option.Partner != partner)
            .Select(option => "#" + lines[option.Partner].TraceId + " " + option.Kind
                + (option.Oppose is { Length: > 0 } opp ? " oppose=" + opp : string.Empty)
                + " reach " + ReachText(option.Reach) + " ReachShare=" + DimLineScore.Format(option.ReachShare)
                + " score " + DimLineScore.Format(option.Total))];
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

    // 08 и торцы 10: до неподвижной точки, idx поглощает кандидатов с other > last. null — пара не склеивается.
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

    // Ось — крайняя по нормали сдвига; встречные (10) — ось проигравшего по счёту. Вес — меньший приоритет (большее значение). HostId и причина — у этой линии.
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

        // Ось этапа и стеновые правила — RoomMergePair (те же, что у 11).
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
        return smallRoom ? context.Score(merged) : merged;
    }

    // Все пары проходят общий поперечный допуск и минимумы счёта; близкие оси получают бонус v.
    // Стены — BlockingParallelWall и OwnWallMaxMm. Вдоль: короткая внутри длинной с выступом торца ≤ CollinearGapMm — вложение,
    // стык без перекрытия — продолжение, перекрытие с большим выступом — слияние. Поперечный сдвиг — AxisPerp.
    // На одной оси положение то же. Правила оси (стены) — у этой оси. Первое нарушенное — в Why.
    // Склейка без замеров: замеры и счёт — Measure; общий счёт пары — ScoreMiss в проходе.
    private static IEnumerable<Join> TryJoin(DimLine left, DimLine right, IReadOnlyList<PlanWallAxes.Axis> walls, ILookup<long, PlanWallAxes.Axis> own, bool shift)
    {
        MergeFrame pair = MergeFrame.Of(left, right);
        if (!VectorHelper.IsParallel(pair.Frame.Direction, pair.Item.Direction))
        {
            double cos = Math.Min(1, Math.Abs(pair.Frame.Direction.DotProduct(pair.Item.Direction)));
            return [Join.Miss("par " + (Math.Acos(cos) * 180 / Math.PI).ToString("0.#", CultureInfo.InvariantCulture) + "deg")];
        }

        if (GapMiss(pair, MergePerpLimit(pair)) is string pairMiss)
        {
            return [Join.Miss(pairMiss)];
        }

        bool nested = pair.CoversItem(DimensionThresholds.CollinearGapMm);
        bool merge = !nested && pair.ItemAlongMax > pair.Frame.AlongMin && pair.ItemAlongMin < pair.Frame.AlongMax;
        string kind = nested ? "nest" : merge ? "merge" : "join";
        return TryBuildAwayFromWall(pair, walls, own, kind, shift);
    }

    // Направление встречной пары выбирается от середины один раз; оси проверяются без подмены стеновой политикой 08/10.
    private static IEnumerable<Join> TryBuildAwayFromWall(
        MergeFrame pair,
        IReadOnlyList<PlanWallAxes.Axis> walls,
        ILookup<long, PlanWallAxes.Axis> own,
        string kind,
        bool allowShift)
    {
        RoomLineCornerJoin.AxisSpan middle = pair.SpanAt(pair.MidPerpOffset);
        int side = 1;
        string? oppose = null;
        if (pair.Item.ShiftOpposes(pair.Frame))
        {
            (side, oppose) = RoomMergePair.OpposeSide(pair, walls);
        }

        double far = side > 0 ? Math.Max(pair.Frame.PerpOffset, pair.ItemPerpOffset) : Math.Min(pair.Frame.PerpOffset, pair.ItemPerpOffset);
        double near = side > 0 ? Math.Min(pair.Frame.PerpOffset, pair.ItemPerpOffset) : Math.Max(pair.Frame.PerpOffset, pair.ItemPerpOffset);
        bool any = false;
        string why = string.Empty;
        foreach (double perp in new[] { far, pair.MidPerpOffset, near }.Distinct())
        {
            RoomLineCornerJoin.AxisSpan axis = pair.SpanAt(perp);
            if (RoomMergePair.PlanAxisMiss(pair, axis, walls, own) is string miss)
            {
                why += (why.Length == 0 ? string.Empty : "; ") + "axis " + DimLineLogText.WholeMm(perp) + " [" + miss + "]";
                continue;
            }

            any = true;
            yield return new Join(Build(pair, side < 0 ? axis.Reversed : axis, oppose), kind, string.Empty, oppose);
        }

        if (any)
        {
            yield break;
        }

        if (allowShift)
        {
            (RoomLineCornerJoin.AxisSpan? shifted, string? miss) = RoomMergePair.ShiftPlanAxis(pair, middle, walls, own, side);
            if (shifted is RoomLineCornerJoin.AxisSpan axis)
            {
                yield return new Join(Build(pair, side < 0 ? axis.Reversed : axis, oppose), kind + " shift", string.Empty, oppose);
                yield break;
            }

            why += miss is null ? string.Empty : ", shift " + miss;
        }

        yield return Join.Miss(why);
    }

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
