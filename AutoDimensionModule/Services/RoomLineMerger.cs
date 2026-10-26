using System.Globalization;
using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineMerger
{
    private static double MergeEnvelopeFt => UnitManager.MmToFoot(Math.Max(
        DimensionThresholds.CollinearGapMm,
        DimensionThresholds.MaxMergePerpMm) + 1);

    public static List<DimLine> MergeInsideRoom(
        IReadOnlyList<DimLine> roomLines,
        DimLineContext context,
        double alongGapMm,
        double perpMm,
        bool smallRoom = false)
    {
        (List<DimLine> visibleLines, List<DimLine> invisibleLines) = SeparateInvisible(roomLines);
        List<DimLine> localMerged = MergeFixedPoint(
            visibleLines,
            context.TraceIds,
            UnitManager.MmToFoot(Math.Max(alongGapMm, perpMm) + 1),
            (left, right) => TryMergeInside(left, right, context, alongGapMm, perpMm, smallRoom));
        localMerged.AddRange(invisibleLines);
        return localMerged;
    }

    public static List<DimLine> MergeAcrossRooms(IReadOnlyList<DimLine> rawLines, DimLineContext context)
    {
        (List<DimLine> visibleRaw, List<DimLine> invisible) = SeparateInvisible(rawLines);
        List<DimLine> merged = MergeByPriority(
            [.. visibleRaw.Select(context.PrepareAndScoreLine)],
            MergeEnvelopeFt,
            context);
        return
        [
            .. DimLineCrowding.Apply(merged, context.GapWalls),
            .. invisible.Select(line => line.WithWallAxisGap(context.GapWalls)),
        ];
    }

    private static List<DimLine> MergeByPriority(IEnumerable<DimLine> scored, double padFt, DimLineContext context)
    {
        const string style = DimLineStyles.CrossMerge;
        DimLineJournal.LogStageMessage(style, "Factors (higher is better): line g=front gap o=own wall proximity (0 without own walls) a=area c=center d=density k=collisions (walls, columns, crossed dim lines) Proportion=clearance ratio Length=length TextMargin=text margin crowd=crowding penalty DensityRows=rows (not in total); "
            + "pair Rooms=rooms Overlap=overlap Shift=normals Proximity=proximity Collinearity=collinearity Common=shared supports, max(faces=shared face share, bonus=shared elements W/(W+1); W=sum(n-1), n=live parallel lines) WallBetween=walls between (+1 none, 0, -1 overlap over threshold) Unique=unique faces of the result (share, 0 if none) Duplicates=face and segment duplicates of the shorter line (share; lines with duplicates go first in the queue); ReachShare=reach");
        List<DimLine> lines = [.. OrderMergeCandidates([.. scored])];
        var alive = new List<bool>(lines.Count);
        var index = new PlanXyIndex(padFt);
        var faceUsage = new FaceUsage();
        var supportUsage = new SupportUsage();
        var crowdNear = new List<int>();
        var queue = new Queue<int>();
        for (int i = 0; i < lines.Count; i++)
        {
            alive.Add(true);
            EnqueueMergeCandidate(i);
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

            CollectNearbyCandidates(index, RoomLineCornerJoin.CreatePaddedBounds(lines[head].Span, padFt), candidate => candidate != head && alive[candidate], near);
            JoinOption? found = null;
            foreach (bool shift in new[] { false, true })
            {
                options.Clear();
                misses.Clear();
                foreach (int candidate in near)
                {
                    DimPairScore pairScore = default;
                    bool pairScored = false;
                    foreach (Join attempt in TryJoin(lines[head], lines[candidate], context.GapWalls, context.Own, shift))
                    {
                        if (!pairScored && attempt.Line is not null)
                        {
                            pairScore = CalculatePairScore(lines[head], lines[candidate], context.GapWalls, supportUsage);
                            DimPairScore bestPair = pairScore with { Unique = 1 };
                            if (bestPair.Total < DimensionThresholds.MergePairMinScore)
                            {
                                misses.Add("#" + lines[candidate].TraceId + " pair-score upper-bound "
                                    + DimLineScore.FormatValue(bestPair.Total) + "<" + DimLineScore.FormatValue(DimensionThresholds.MergePairMinScore)
                                    + " " + bestPair.FormatFactors());
                                break;
                            }

                            pairScored = true;
                        }

                        Join join = EvaluateMerge(
                            attempt, lines[head], lines[candidate], pairScore, context, faceUsage,
                            joined => CollectCrowdingNeighbours(joined, head, candidate), out DimPairScore attemptPair);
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

                found = SelectBestMerge(options, lines, context, shift);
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
                    DimLineJournal.LogStageMessage(style, "#" + h.TraceId + " stay " + near.Count + " near "
                        + DimLineLogText.FormatGeometry(h.Direction, h.ShiftNormal, h.AlongMin, h.AlongMax, h.PerpOffset) + DescribeRejections(misses));
                }

                continue;
            }

            int partner = best.Partner;
            DimLine merged = best.Line with
            {
                TraceId = context.TraceIds.Allocate(lines[head].TraceId, lines[partner].TraceId),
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
            EnqueueMergeCandidate(lines.Count - 1);
            DimLineJournal.LogStageMessage(style, "#" + lines[head].TraceId + "+#" + lines[partner].TraceId
                + "→#" + merged.TraceId + " " + best.Kind
                + (best.Oppose is { Length: > 0 } opp ? " oppose=" + opp : string.Empty)
                + " reach " + FormatReachCount(best.Reach) + " score " + DimLineScore.FormatValue(best.Total)
                + " (" + best.Score + " + " + best.Pair + " ReachShare=" + DimLineScore.FormatValue(best.ReachShare) + ")"
                + DescribeAlternatives(options, partner, lines) + DescribeRejections(misses));
        }

        if (lonely.Count > 0)
        {
            DimLineJournal.LogStageMessage(style, "no candidates in envelope " + string.Join(" ", lonely));
        }

        if (DimLineJournal.IsDebugEnabled(DimStep.Analysis))
        {
            for (int i = 0; i < lines.Count; i++)
            {
                if (alive[i] && lines[i].TextPacking is PairTextPacking.Result text)
                {
                    lines[i] = lines[i] with { TextForecast = text.Forecast };
                }
            }
        }

        return [.. lines.Where((_, i) => alive[i])];

        // Crowding of a candidate is measured against live lines except its two sources.
        List<DimLine> CollectCrowdingNeighbours(DimLine joined, int head, int partner)
        {
            CollectNearbyCandidates(index, RoomLineCornerJoin.CreatePaddedBounds(joined.Span, DimLineCrowding.ReachFt),
                other => other != head && other != partner && alive[other], crowdNear);
            return [.. crowdNear.Select(other => lines[other])];
        }

        void EnqueueMergeCandidate(int i)
        {
            index.Add(i, RoomLineCornerJoin.CreatePaddedBounds(lines[i].Span, padFt));
            faceUsage.Add(lines[i].ReferenceFaces);
            supportUsage.Add(lines[i]);
            queue.Enqueue(i);
        }
    }

    private static Join EvaluateMerge(
        Join join,
        DimLine left,
        DimLine right,
        DimPairScore pairScore,
        DimLineContext context,
        FaceUsage faceUsage,
        Func<DimLine, IReadOnlyList<DimLine>> crowdingNeighbours,
        out DimPairScore scoredPair)
    {
        scoredPair = pairScore;
        join = ScoreMergedLine(join, context);
        if (join.Line is not DimLine scored)
        {
            return join;
        }

        DimLine joined = DimLineCrowding.Apply(scored, crowdingNeighbours(scored), context.GapWalls);
        join = join with { Line = joined };

        scoredPair = pairScore with { Unique = faceUsage.CalculateUniqueShare(joined.ReferenceFaces, left.ReferenceFaces, right.ReferenceFaces) };
        string packing = joined.TextPacking is PairTextPacking.Result text ? " " + DescribeTextPacking(text) : string.Empty;
        return GetScoreRejectionReason(joined.Score!.Value, scoredPair, DimensionThresholds.MergeMinScore) is string why
            ? Join.Rejected(why.StartsWith("pair-score", StringComparison.Ordinal) ? why : why + packing)
            : join;
    }

    private static string DescribeTextPacking(PairTextPacking.Result text)
    {
        PairTextPacking.BufferSpace space = text.Space;
        string obstacle = space.Obstacle is PairTextPacking.Segment segment
            ? (segment.DimLineId == 0 ? "boundary " : "dimline #" + segment.DimLineId + " ")
                + FormatPackingPoint(segment.Start) + ".." + FormatPackingPoint(segment.End)
            : "none";
        return "packing rows " + text.Rows + " depth " + FormatPackingDistance(space.DepthFt)
            + " height " + FormatPackingDistance(space.HeightFt) + " gap " + FormatPackingDistance(space.GapFt) + " " + obstacle;
    }

    private static string FormatPackingPoint(TextLayout.LabelPoint point)
        => FormatPackingDistance(point.X) + "," + FormatPackingDistance(point.Y);

    private static string FormatPackingDistance(double feet)
        => double.IsPositiveInfinity(feet) ? "max" : UnitManager.FootToWholeMm(feet).ToString(CultureInfo.InvariantCulture);

    // Сначала линии с дублем грани у соседней линии, затем большая площадь и шаг плотности.
    internal static IEnumerable<DimLine> OrderMergeCandidates(IReadOnlyList<DimLine> scored)
    {
        bool[] duplicated = MarkDuplicatedLines(scored);
        return Enumerable.Range(0, scored.Count)
            .OrderByDescending(i => duplicated[i])
            .ThenByDescending(i => scored[i].CalculateMeanIsoperimetricAreaFtSq() ?? 0)
            .ThenByDescending(i => scored[i].Score!.Value.DensityStepMm)
            .Select(i => scored[i]);
    }

    // shortcut: перебор всех пар линий; убрать вместе с ключом порядка после очереди по лучшему счёту (шаг 4 плана).
    private static bool[] MarkDuplicatedLines(IReadOnlyList<DimLine> lines)
    {
        var duplicated = new bool[lines.Count];
        double[][] own = [.. lines.Select(static line => ReferenceAlongMm(line, line))];
        for (int i = 0; i < lines.Count; i++)
        {
            for (int j = i + 1; j < lines.Count; j++)
            {
                if ((!duplicated[i] || !duplicated[j])
                    && DimensionAnalysis.AreNeighboringChains(lines[i], lines[j])
                    && FaceDuplicates.Count(own[i], ReferenceAlongMm(lines[j], lines[i])).Faces > 0)
                {
                    duplicated[i] = true;
                    duplicated[j] = true;
                }
            }
        }

        return duplicated;
    }

    internal static string? GetScoreRejectionReason(DimLineScore line, DimPairScore pair, double minScore)
    {
        double lineMin = DimensionThresholds.MergeLineMinScore;
        if (line.Total < lineMin)
        {
            return "line-score " + DimLineScore.FormatValue(line.Total) + "<" + DimLineScore.FormatValue(lineMin) + " " + line.FormatFactors();
        }

        double pairMin = DimensionThresholds.MergePairMinScore;
        double pairTotal = pair.Total;
        if (pairTotal < pairMin)
        {
            return "pair-score " + DimLineScore.FormatValue(pairTotal) + "<" + DimLineScore.FormatValue(pairMin) + " " + pair.FormatFactors();
        }

        double mergeMin = DimensionThresholds.MergeResultMinScore;
        double result = line.TextMargin + line.Proportion + line.Length;
        if (result < mergeMin)
        {
            return "merge-score " + DimLineScore.FormatValue(result) + "<" + DimLineScore.FormatValue(mergeMin) + " " + line.FormatFactors();
        }

        return line.Total + pairTotal < minScore
            ? "score " + DimLineScore.FormatValue(line.Total + pairTotal) + "<" + DimLineScore.FormatValue(minScore) + " " + line.FormatFactors() + " " + pair.FormatFactors()
            : null;
    }

    private readonly record struct Join(DimLine? Line, string Kind, string Why, string? Oppose = null)
    {
        public static Join Rejected(string why) => new(null, string.Empty, why);
    }

    private static DimPairScore CalculatePairScore(DimLine left, DimLine right, IReadOnlyList<PlanWallAxes.Axis> walls, SupportUsage supportUsage)
    {
        MergeFrame pair = MergeFrame.Create(left, right);
        double gapMm = UnitManager.FootToWholeMm(Math.Abs(pair.ItemPerpOffset - pair.Frame.PerpOffset));
        double rooms = DimPairScore.RoomsShare(left.Rooms.Count > 0, right.Rooms.Count > 0, SharesRoom(left, right));
        double shift = DimPairScore.ShiftShare(left.HasOpposingShift(right));
        (double supportShare, string supportDetails) = supportUsage.MeasureSharedSupports(left, right);
        double facesShare = DimPairScore.SharedFacesShare(left.ReferenceFaces, right.ReferenceFaces);
        return DimPairScore.Calculate(gapMm, rooms, shift) with
        {
            Overlap = DimPairScore.OverlapShare(pair.AlongOverlap, pair.ItemLength),
            Collinearity = DimPairScore.CollinearityShare(gapMm, UnitManager.FootToWholeMm(-pair.AlongOverlap)),
            Common = DimPairScore.CommonShare(facesShare, supportShare),
            CommonDetails = "faces=" + DimLineScore.FormatValue(facesShare) + " bonus=" + DimLineScore.FormatValue(supportShare) + " " + supportDetails,
            WallBetween = PlanWallAxes.CalculateWallSeparationScore(pair.Frame.Span, pair.ItemSpan, walls),
            Duplicates = FaceDuplicates.Share(ReferenceAlongMm(left, left), ReferenceAlongMm(right, left)),
        };
    }

    // Позиции граней line вдоль оси frame, мм, по возрастанию; проекция та же, что у DimLine.ProjectInto.
    private static double[] ReferenceAlongMm(DimLine line, DimLine frame)
    {
        var along = new double[line.ReferenceAlongFt.Count];
        for (int k = 0; k < along.Length; k++)
        {
            double feet = line.ReferenceAlongFt[k];
            along[k] = UnitManager.FootToMm(ReferenceEquals(line, frame)
                ? feet
                : SegmentMergePredicate.ProjectInto(frame.Direction, frame.ShiftNormal, line.Direction, line.ShiftNormal, feet, feet, line.PerpOffset).AlongMin);
        }

        Array.Sort(along);
        return along;
    }

    private readonly record struct JoinOption(int Partner, DimLine Line, string Kind, int Reach, DimPairScore Pair, string? Oppose = null)
    {
        public DimLineScore Score => Line.Score!.Value;

        public double ReachShare => Reach / 5.0;

        public double Total => Score.Total + Pair.Total + ReachShare + Pair.Duplicates;
    }

    private static JoinOption? SelectBestMerge(
        List<JoinOption> options,
        List<DimLine> lines,
        DimLineContext context,
        bool shift)
    {
        int[] partners = [.. options.Select(static option => option.Partner).Distinct()];
        for (int i = 0; i < options.Count; i++)
        {
            JoinOption option = options[i];
            int reach = CountReachablePartners(option, partners, lines, context, shift);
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

    private static int CountReachablePartners(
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

    private static string FormatReachCount(int reach) => reach >= 5 ? "5+" : reach.ToString(CultureInfo.InvariantCulture);

    private static string DescribeAlternatives(List<JoinOption> options, int partner, List<DimLine> lines)
    {
        string[] alternatives = [.. options
            .Where(option => option.Partner != partner)
            .Select(option => "#" + lines[option.Partner].TraceId + " " + option.Kind
                + (option.Oppose is { Length: > 0 } opp ? " oppose=" + opp : string.Empty)
                + " reach " + FormatReachCount(option.Reach) + " ReachShare=" + DimLineScore.FormatValue(option.ReachShare)
                + " score " + DimLineScore.FormatValue(option.Total))];
        return alternatives.Length == 0 ? string.Empty : " | alt " + string.Join(", ", alternatives);
    }

    private static readonly string[] GapPrefixes = ["perp ", "along ", "par "];

    private static string DescribeRejections(List<string> misses)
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
                    index.Add(i, RoomLineCornerJoin.CreatePaddedBounds(lines[i].Span, padFt));
                }
            }

            for (int idx = 0; idx < count; idx++)
            {
                if (!alive[idx])
                {
                    continue;
                }

                int last = idx;
                while (FindMergePartner(index, idx, last, out int other) is DimLine merged)
                {
                    lines[idx] = merged with { TraceId = traceIds.Allocate(lines[idx].TraceId, lines[other].TraceId) };
                    alive[other] = false;
                    mergedAny = true;
                    last = other;
                }
            }
        }

        return [.. lines.Where((_, i) => alive[i])];

        DimLine? FindMergePartner(PlanXyIndex index, int idx, int last, out int other)
        {
            CollectNearbyCandidates(index, RoomLineCornerJoin.CreatePaddedBounds(lines[idx].Span, padFt), candidate => candidate > idx && alive[candidate], near);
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

    private static void CollectNearbyCandidates(PlanXyIndex index, XyBox box, Func<int, bool> keep, List<int> into)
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


    private static double MergePerpLimit(MergeFrame pair)
    {
        double perpMm = BoundaryWeightExtensions.GetMergeGapMm(pair.Frame.Weight, pair.Item.Weight);
        if (SharesRoom(pair.Frame, pair.Item) || (pair.Frame.Rooms.Count == 0 && pair.Item.Rooms.Count == 0))
        {
            perpMm += DimensionThresholds.SameRoomMergePerpExtraMm;
        }

        return pair.GetGapLimitForShift(perpMm);
    }

    private static string? GetGapRejectionReason(MergeFrame pair, double perpMm)
    {
        double gapMm = DimensionThresholds.CollinearGapMm;
        if (!pair.AreParallelWithinGap(perpMm))
        {
            return "perp " + DimLineLogText.FormatFeetAsWholeMm(Math.Abs(pair.ItemPerpOffset - pair.Frame.PerpOffset)) + ">" + DimLineLogText.FormatMillimeters(perpMm);
        }

        return pair.AreAlongRangesConnected(UnitManager.MmToFoot(gapMm))
            ? null
            : "along " + DimLineLogText.FormatFeetAsWholeMm(Math.Abs(Math.Max(pair.ItemAlongMin - pair.Frame.AlongMax, pair.Frame.AlongMin - pair.ItemAlongMax))) + ">" + DimLineLogText.FormatMillimeters(gapMm);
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

    private static DimLine? TryMergeInside(
        DimLine left,
        DimLine right,
        DimLineContext context,
        double alongGapMm,
        double perpMm,
        bool smallRoom)
    {
        IReadOnlyList<PlanWallAxes.Axis> walls = context.GapWalls;
        MergeFrame pair = MergeFrame.Create(left, right);
        bool perpOk = smallRoom ? pair.AreParallelWithinShiftLimit(perpMm) : pair.HaveSameShiftWithinGap(perpMm);
        if (!perpOk || !pair.AreAlongRangesConnected(UnitManager.MmToFoot(alongGapMm)))
        {
            return null;
        }

        RoomLineCornerJoin.AxisSpan preferred = RoomMergePair.GetPreferredInsideAxis(pair);
        (RoomLineCornerJoin.AxisSpan? walled, _, _) = RoomMergePair.ChooseWallConstrainedAxis(
            pair, preferred, walls, context.Own, allowShift: true);
        if (walled is not RoomLineCornerJoin.AxisSpan chosen)
        {
            return null;
        }

        RoomLineCornerJoin.AxisSpan axis = chosen.ShiftNormal.DotProduct(preferred.ShiftNormal) < 0 ? chosen.Reversed : chosen;

        DimLine source = pair.Frame.Weight >= pair.Item.Weight ? pair.Frame : pair.Item;
        DimLine merged = WithPerimeterWallAxes(BuildMergedLine(pair, axis) with
        {
            Weight = source.Weight,
            HostId = source.HostId,
            WeightWhy = source.WeightWhy,
        }, walls);
        return smallRoom ? context.RecalculateScore(merged) : merged;
    }

    private static IEnumerable<Join> TryJoin(DimLine left, DimLine right, IReadOnlyList<PlanWallAxes.Axis> walls, ILookup<long, PlanWallAxes.Axis> own, bool shift)
    {
        MergeFrame pair = MergeFrame.Create(left, right);
        if (!VectorHelper.IsParallel(pair.Frame.Direction, pair.Item.Direction))
        {
            double cos = Math.Min(1, Math.Abs(pair.Frame.Direction.DotProduct(pair.Item.Direction)));
            return [Join.Rejected("par " + (Math.Acos(cos) * 180 / Math.PI).ToString("0.#", CultureInfo.InvariantCulture) + "deg")];
        }

        if (GetGapRejectionReason(pair, MergePerpLimit(pair)) is string pairMiss)
        {
            return [Join.Rejected(pairMiss)];
        }

        bool nested = pair.CoversItem(DimensionThresholds.CollinearGapMm);
        bool merge = !nested && pair.ItemAlongMax > pair.Frame.AlongMin && pair.ItemAlongMin < pair.Frame.AlongMax;
        string kind = nested ? "nest" : merge ? "merge" : "join";
        return TryBuildAwayFromWall(pair, walls, own, kind, shift);
    }

    private static IEnumerable<Join> TryBuildAwayFromWall(
        MergeFrame pair,
        IReadOnlyList<PlanWallAxes.Axis> walls,
        ILookup<long, PlanWallAxes.Axis> own,
        string kind,
        bool allowShift)
    {
        RoomLineCornerJoin.AxisSpan middle = pair.CreateSpanAtOffset(pair.MidPerpOffset);
        int side = 1;
        string? oppose = null;
        if (pair.Item.HasOpposingShift(pair.Frame))
        {
            (side, oppose) = RoomMergePair.ChooseOpposingSide(pair, walls);
        }

        double far = side > 0 ? Math.Max(pair.Frame.PerpOffset, pair.ItemPerpOffset) : Math.Min(pair.Frame.PerpOffset, pair.ItemPerpOffset);
        double near = side > 0 ? Math.Min(pair.Frame.PerpOffset, pair.ItemPerpOffset) : Math.Max(pair.Frame.PerpOffset, pair.ItemPerpOffset);
        bool any = false;
        string why = string.Empty;
        foreach (double perp in new[] { far, pair.MidPerpOffset, near }.Distinct())
        {
            RoomLineCornerJoin.AxisSpan axis = pair.CreateSpanAtOffset(perp);
            if (RoomMergePair.GetPlanAxisRejectionReason(pair, axis, walls, own) is string miss)
            {
                why += (why.Length == 0 ? string.Empty : "; ") + "axis " + DimLineLogText.FormatFeetAsWholeMm(perp) + " [" + miss + "]";
                continue;
            }

            any = true;
            yield return new Join(BuildMergedLine(pair, side < 0 ? axis.Reversed : axis, oppose), kind, string.Empty, oppose);
        }

        if (any)
        {
            yield break;
        }

        if (allowShift)
        {
            (RoomLineCornerJoin.AxisSpan? shifted, string? miss) = RoomMergePair.TryShiftPlanAxis(pair, middle, walls, own, side);
            if (shifted is RoomLineCornerJoin.AxisSpan axis)
            {
                yield return new Join(BuildMergedLine(pair, side < 0 ? axis.Reversed : axis, oppose), kind + " shift", string.Empty, oppose);
                yield break;
            }

            why += miss is null ? string.Empty : ", shift " + miss;
        }

        yield return Join.Rejected(why);
    }

    private static Join ScoreMergedLine(Join join, DimLineContext context)
        => join.Line is DimLine built ? join with { Line = context.PrepareAndScoreLine(WithPerimeterWallAxes(built, context.GapWalls)) } : join;

    private static DimLine WithPerimeterWallAxes(DimLine line, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        DimLine bare = line with { WallAxes = null };
        return line.IsPerimeter ? bare.WithWallAxis(walls) : bare;
    }

    private static DimLine BuildMergedLine(MergeFrame pair, RoomLineCornerJoin.AxisSpan target, string? oppose = null)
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
        DimLine weightSource = frame.Weight.ChooseHigherPriority(item.Weight) == frame.Weight ? frame : item;
        IReadOnlyList<ElementId> own = [.. frame.OwnBoundaryElementIds.Union(item.OwnBoundaryElementIds)];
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
            Chords = UnionDistinctChords(frame.Chords, item.Chords),
            OwnBoundaryElementIds = own,
            Adopted = adopted,
            PerpendicularOnly = frame.PerpendicularOnly && item.PerpendicularOnly,
            StrippedIds = [.. frame.StrippedIds.Union(item.StrippedIds)],
            Oppose = oppose ?? (frame.Oppose ?? item.Oppose),
        };
    }

    private static List<Line> UnionDistinctChords(IReadOnlyList<Line> left, IReadOnlyList<Line> right)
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
