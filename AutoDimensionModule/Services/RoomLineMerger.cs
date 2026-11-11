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
        => MergeAcrossRoomsCore(rawLines, context, exhaustive: false);

    internal static DimLine? BuildFinalCollinearLine(DimLine left, DimLine right, RoomLineCornerJoin.AxisSpan axis, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        MergeFrame pair = MergeFrame.Create(left, right);
        if (!pair.HaveSameShiftWithinGap(RoomMergePair.CollinearSameLineMm)
            || !pair.AreAlongRangesConnected(UnitManager.MmToFoot(300))
            || PlanWallAxes.CalculateWallSeparationScore(pair.Frame.Span, pair.ItemSpan, walls) < 0)
        {
            return null;
        }

        // A NoShift parent must not impose its canonical side on the shifted parent.
        DimLine? shifted = pair.Frame.NoShift == pair.Item.NoShift ? null : pair.Frame.NoShift ? pair.Item : pair.Frame;
        if (shifted is not null && axis.ShiftNormal.DotProduct(shifted.ShiftNormal) < 0)
        {
            axis = axis.Reversed;
        }

        return WithPerimeterWallAxes(BuildMergedLine(pair, axis), walls);
    }

    internal static bool PreservesFinalMeasurements(ChainFact[] parents, ChainFact joined)
    {
        HashSet<PlanMeasure> required = PlanCoverage.CollectMeasuredPairs(parents);
        HashSet<PlanMeasure> actual = PlanCoverage.CollectMeasuredPairs([joined]);
        return PlanCoverage.FindLostMeasures(required, actual).Length == 0;
    }

    // Full greedy schedule is the differential oracle for the bound-based search.
    internal static List<DimLine> MergeAcrossRoomsExhaustively(IReadOnlyList<DimLine> rawLines, DimLineContext context)
        => MergeAcrossRoomsCore(rawLines, context, exhaustive: true);

    private static List<DimLine> MergeAcrossRoomsCore(IReadOnlyList<DimLine> rawLines, DimLineContext context, bool exhaustive)
    {
        (List<DimLine> visible, List<DimLine> invisible) = SeparateInvisible(rawLines);
        List<DimLine> lines = [.. visible.Select(context.PrepareAndScoreMergedLine)];
        DimLineJournal.LogStageMessage(DimLineStyles.CrossMerge,
            "Factors (higher is better): line gap=front gap own=own wall meanDens=mean face density clash=collisions prop=clearance ratio len=length; area, stepDens, crowd not counted here; "
            + "pair Rooms=rooms Overlap=overlap Shift=normals Collinearity=longitudinal gap Common=shared supports, max(faces=shared face share, bonus=shared elements) Unique=unique result faces WallBetween=walls between Duplicates=duplicate faces and segments (included once) Center=midpoint distance; best total first, upper bounds clash=1 Unique=1; "
            + "stay reasons: offset=distance between parallel lines over limit, gap=ends further apart than limit, wall=no shared wall axis, pair-score/line-score=score below minimum, upper-bound=pruned by optimistic bound; a line row shows count per reason and the nearest miss");
        var counts = new MergeCounts(exhaustive);
        while (FindBestMerge(lines, context, counts) is JoinOption best)
        {
            DimLine left = lines[best.Head];
            DimLine right = lines[best.Partner];
            DimLine merged = best.Line with { TraceId = context.TraceIds.Allocate(left.TraceId, right.TraceId) };
            DimLineJournal.LogStageMessage(DimLineStyles.CrossMerge,
                "#" + left.TraceId + "+#" + right.TraceId + "→#" + merged.TraceId + " " + best.Kind
                + " score " + DimLineScore.FormatValue(best.Total) + " (" + best.Score + " + " + best.Pair + ")");
            lines.RemoveAt(best.Partner);
            lines.RemoveAt(best.Head);
            lines.Add(merged);
            // Common, Unique and crossings can change globally. Reopen even previously pruned pairs.
        }

        DimLineJournal.LogStageMessage(DimLineStyles.CrossMerge,
            $"Merge evaluations: cheap {counts.Cheap}, full {counts.Full}, reused {counts.Reused}, proven pruned {counts.Pruned}; source full {visible.Count}");
        LogFinalStays(lines, counts);
        return
        [
            // Later stages need the full score, including the coefficients the merge did not count.
            .. DimLineCrowding.RecalculateCrowdingAndCrossings([.. lines.Select(context.RecalculateScore)], context.GapObstacles),
            .. invisible.Select(context.WithWallAxisGap),
        ];
    }

    private static JoinOption? FindBestMerge(List<DimLine> lines, DimLineContext context, MergeCounts counts)
    {
        counts.StartPass();
        var index = new PlanXyIndex(MergeEnvelopeFt);
        var faces = new FaceUsage();
        var supports = new SupportUsage();
        for (int i = 0; i < lines.Count; i++)
        {
            index.Add(i, RoomLineCornerJoin.CreatePaddedBounds(lines[i].Span, MergeEnvelopeFt));
            faces.Add(lines[i].ReferenceFaces);
            supports.Add(lines[i]);
        }

        List<MergeCandidate> candidates = BuildMergeCandidates(lines, context, index, supports, counts);
        var queue = new SortedSet<(double NegativeBound, int Index)>();
        for (int i = 0; i < candidates.Count; i++)
        {
            queue.Add((counts.Exhaustive ? 0 : -candidates[i].UpperBound, i));
        }

        var options = new List<JoinOption>();
        double maximum = double.NegativeInfinity;
        while (queue.Count > 0)
        {
            (double negativeBound, int i) = queue.Min;
            // The bound is above any skipped total, so a candidate below the tie band of the best can never win or tie.
            if (!counts.Exhaustive && -negativeBound < maximum - DimensionThresholds.DimLineScoreTieShare)
            {
                counts.Pruned += queue.Count;
                break;
            }

            queue.Remove(queue.Min);
            MergeCandidate candidate = candidates[i];
            var nearby = new List<int>();
            XyBox crossingBounds = RoomLineCornerJoin.CreatePaddedBounds(candidate.Cached.Join.Line!.Span, 0);
            CollectNearbyCandidates(index, crossingBounds, k => k != candidate.Head && k != candidate.Partner, nearby);
            var neighbours = new DimLine[nearby.Count];
            for (int k = 0; k < nearby.Count; k++)
            {
                neighbours[k] = lines[nearby[k]];
            }
            (Join join, DimPairScore pair) = EvaluateMerge(candidate, lines, context, faces, neighbours, counts);
            if (join.Line is DimLine joined)
            {
                int minTrace = Math.Min(lines[candidate.Head].TraceId, lines[candidate.Partner].TraceId);
                int maxTrace = Math.Max(lines[candidate.Head].TraceId, lines[candidate.Partner].TraceId);
                var option = new JoinOption(candidate.Head, candidate.Partner, minTrace, maxTrace, joined, join.Kind, pair, join.Oppose);
                options.Add(option);
                maximum = Math.Max(maximum, option.Total);
            }
            else if (join.Why.Length > 0)
            {
                counts.NoteStay(lines[candidate.Head].TraceId, lines[candidate.Partner].TraceId, join.Why);
            }
        }

        return SelectBestMerge(options);
    }

    private static List<MergeCandidate> BuildMergeCandidates(List<DimLine> lines, DimLineContext context, PlanXyIndex index, SupportUsage supports, MergeCounts counts)
    {
        var candidates = new List<MergeCandidate>();
        var near = new List<int>();
        for (int head = 0; head < lines.Count; head++)
        {
            DimLine left = lines[head];
            CollectNearbyCandidates(index, RoomLineCornerJoin.CreatePaddedBounds(left.Span, MergeEnvelopeFt), partner => partner > head, near);
            foreach (int partner in near)
            {
                DimLine right = lines[partner];
                CachedPair cachedPair = GetOrCreatePair(left, right, context, counts);
                DimPairScore pair = CompletePairScore(cachedPair.BasePair, cachedPair.FacesShare, left, right, supports);
                DimPairScore pairUpper = pair with { Unique = 1 };
                foreach (CachedJoin cachedJoin in cachedPair.Joins)
                {
                    Join join = cachedJoin.Join;
                    if (join.Line is null)
                    {
                        if (join.Why.Length > 0)
                        {
                            counts.NoteStay(left.TraceId, right.TraceId, join.Why);
                        }
                        continue;
                    }

                    counts.Cheap += counts.Exhaustive ? 0 : 1;
                    DimLineScore upper = cachedJoin.Upper;
                    if (!counts.Exhaustive && GetScoreRejectionReason(upper, pairUpper) is string why)
                    {
                        counts.Pruned++;
                        counts.NoteStay(left.TraceId, right.TraceId, "upper-bound " + why + " (Unique=1: upper bound)" + DescribePair(left, right));
                        continue;
                    }

                    candidates.Add(new(head, partner, cachedJoin, pair, upper.Total + pairUpper.Total));
                }
            }
        }

        return candidates;
    }

    private static CachedPair GetOrCreatePair(DimLine left, DimLine right, DimLineContext context, MergeCounts counts)
    {
        if (!counts.Exhaustive && counts.Pairs.TryGetValue((left, right), out CachedPair? existing))
        {
            return existing;
        }

        (DimPairScore basePair, double facesShare) = CalculateBasePairScore(left, right, context.GapWalls);
        var joins = new List<CachedJoin>();
        foreach (Join join in TryJoin(left, right, context.GapWalls, context.Own, shift: true))
        {
            DimLineScore upper = !counts.Exhaustive && join.Line is DimLine built
                ? context.CalculateMergeScoreUpperBound(WithPerimeterWallAxes(built, context.GapWalls))
                : default;
            joins.Add(new CachedJoin(join, upper));
        }

        var created = new CachedPair(basePair, facesShare, [.. joins]);
        if (!counts.Exhaustive)
        {
            counts.Pairs.Add((left, right), created);
        }

        return created;
    }

    private static (Join Join, DimPairScore Pair) EvaluateMerge(MergeCandidate candidate, List<DimLine> lines, DimLineContext context, FaceUsage faceUsage, IReadOnlyList<DimLine> neighbours, MergeCounts counts)
    {
        Join join;
        if (!counts.Exhaustive && candidate.Cached.Scored is Join cachedScored)
        {
            counts.Reused++;
            join = cachedScored;
        }
        else
        {
            counts.Full++;
            join = ScoreMergedLine(candidate.Cached.Join, context);
            if (!counts.Exhaustive)
            {
                candidate.Cached.Scored = join;
            }
        }

        if (join.Line is not DimLine scored)
        {
            return (join, candidate.Pair);
        }

        DimLine joined = scored with { Score = scored.Score!.Value with { LineCrossings = DimLineCrowding.CountCrossings(scored, neighbours) } };
        join = join with { Line = joined };
        DimPairScore scoredPair = candidate.Pair with
        {
            Unique = faceUsage.CalculateUniqueShare(joined.ReferenceFaces, lines[candidate.Head].ReferenceFaces, lines[candidate.Partner].ReferenceFaces),
        };
        Join accepted = GetScoreRejectionReason(joined.Score!.Value, scoredPair) is string why ? Join.Rejected(why) : join;
        return (accepted, scoredPair);
    }

    private sealed class ReferencePairComparer : IEqualityComparer<(DimLine Left, DimLine Right)>
    {
        internal static ReferencePairComparer Instance { get; } = new();

        public bool Equals((DimLine Left, DimLine Right) x, (DimLine Left, DimLine Right) y)
            => ReferenceEquals(x.Left, y.Left) && ReferenceEquals(x.Right, y.Right);

        public int GetHashCode((DimLine Left, DimLine Right) obj)
            => unchecked((System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Left) * 397)
                ^ System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Right));
    }

    private sealed class CachedJoin(Join join, DimLineScore upper)
    {
        internal Join Join { get; } = join;
        internal DimLineScore Upper { get; } = upper;
        internal Join? Scored { get; set; }
    }

    private sealed record CachedPair(DimPairScore BasePair, double FacesShare, CachedJoin[] Joins);

    private sealed class MergeCounts(bool exhaustive)
    {
        internal bool Exhaustive { get; } = exhaustive;
        internal int Cheap { get; set; }
        internal int Full { get; set; }
        internal int Reused { get; set; }
        internal int Pruned { get; set; }
        internal Dictionary<(DimLine Left, DimLine Right), CachedPair> Pairs { get; } = new(ReferencePairComparer.Instance);
        internal List<(int First, int Second, string Why)> Stays { get; } = [];

        private readonly HashSet<(int First, int Second, string Why)> _stayKeys = [];

        internal void StartPass()
        {
            Stays.Clear();
            _stayKeys.Clear();
        }

        internal void NoteStay(int first, int second, string why)
        {
            // Perpendicular lines are neighbours in the square index only; they can never merge.
            if (why.StartsWith("par ", StringComparison.Ordinal))
            {
                return;
            }

            if (_stayKeys.Add((first, second, why)))
            {
                Stays.Add((first, second, why));
            }
        }
    }

    // Only the last pass survives the loop, so log its refusals once and summarize the outcome per line.
    private static void LogFinalStays(List<DimLine> lines, MergeCounts counts)
    {
        foreach ((int first, int second, string why) in counts.Stays)
        {
            DimLineJournal.LogStageMessage(
                DimLineStyles.CrossMerge, "#" + first + "+#" + second + " stay " + why);
        }

        var tallies = new Dictionary<int, Dictionary<string, StayTally>>();
        foreach ((int first, int second, string why) in counts.Stays)
        {
            AddStayTally(tallies, first, why);
            AddStayTally(tallies, second, why);
        }

        foreach (DimLine line in lines)
        {
            string stay = tallies.TryGetValue(line.TraceId, out Dictionary<string, StayTally>? reasons)
                ? FormatStay(reasons)
                : "0: no pairs";
            DimLineJournal.LogStageMessage(DimLineStyles.CrossMerge,
                "#" + line.TraceId + " stay " + stay + " "
                + DimLineLogText.FormatGeometry(line.Direction, line.ShiftNormal, line.AlongMin, line.AlongMax, line.PerpOffset));
        }
    }

    // Nearest miss per reason, so one row answers why a line stayed and by how much.
    private static void AddStayTally(Dictionary<int, Dictionary<string, StayTally>> tallies, int trace, string why)
    {
        if (!tallies.TryGetValue(trace, out Dictionary<string, StayTally>? reasons))
        {
            reasons = [];
            tallies[trace] = reasons;
        }

        string code = StayCode(why);
        (string detail, double miss) = NearestMiss(why);
        reasons[code] = reasons.TryGetValue(code, out StayTally seen) && seen.Miss <= miss
            ? seen with { Count = seen.Count + 1 }
            : new StayTally(1, detail, miss);
    }

    private static string FormatStay(Dictionary<string, StayTally> reasons)
        => reasons.Values.Sum(static tally => tally.Count) + ": " + string.Join(", ", reasons
            .OrderByDescending(static pair => pair.Value.Count)
            .ThenBy(static pair => pair.Key, StringComparer.Ordinal)
            .Select(static pair => pair.Key + " " + pair.Value.Count
                + (pair.Value.Detail.Length == 0 ? string.Empty : " (" + pair.Value.Detail + ")")));

    internal static string StayCode(string why)
    {
        string text = StripUpperBound(why);
        int space = text.IndexOf(' ');
        string head = space < 0 ? text : text[..space];
        return head switch
        {
            "perp" => "offset",
            "along" => "gap",
            "axis" or "shift" => "wall",
            _ => head,
        };
    }

    private static string StripUpperBound(string why)
        => why.StartsWith("upper-bound ", StringComparison.Ordinal) ? why["upper-bound ".Length..] : why;

    // "perp 2470>1250" → ("2470>1250", 1220); "axis ..." → ("", +inf)
    internal static (string Detail, double Miss) NearestMiss(string why)
    {
        string text = StripUpperBound(why);
        int space = text.IndexOf(' ');
        if (space < 0)
        {
            return (string.Empty, double.MaxValue);
        }

        int end = text.IndexOf(' ', space + 1);
        string token = end < 0 ? text[(space + 1)..] : text[(space + 1)..end];
        int mark = token.IndexOf('>');
        if (mark < 0)
        {
            mark = token.IndexOf('<');
        }

        if (mark <= 0
            || !double.TryParse(token[..mark], NumberStyles.Float, CultureInfo.InvariantCulture, out double got)
            || !double.TryParse(token[(mark + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out double limit))
        {
            return (string.Empty, double.MaxValue);
        }

        return (token, token[mark] == '>' ? got - limit : limit - got);
    }

    private readonly record struct StayTally(int Count, string Detail, double Miss);

    private readonly record struct MergeCandidate(int Head, int Partner, CachedJoin Cached, DimPairScore Pair, double UpperBound);

    // Inputs behind the pair factors (overlap, perp offset, rooms), so a refusal is readable without the other log sections.
    private static string DescribePair(DimLine first, DimLine second)
        => " | " + DescribeLine(first) + " ; " + DescribeLine(second);

    private static string DescribeLine(DimLine line)
        => "#" + line.TraceId + " rooms=" + DimLineSnapshots.FormatRoomIds(line) + " "
            + DimLineLogText.FormatGeometry(line.Direction, line.ShiftNormal, line.AlongMin, line.AlongMax, line.PerpOffset);

    internal static string? GetScoreRejectionReason(DimLineScore line, DimPairScore pair)
    {
        double pairMin = DimensionThresholds.MergePairMinScore;
        double pairTotal = pair.Total;
        if (pairTotal < pairMin)
        {
            return "pair-score " + DimLineScore.FormatValue(pairTotal) + "<" + DimLineScore.FormatValue(pairMin) + " " + pair.FormatFactors() + " short " + DimLineScore.FormatValue(pairMin - pairTotal)
                + (pair.Inputs is null ? string.Empty : " inputs: " + pair.Inputs);
        }

        double lineMin = DimensionThresholds.MergeLineMinScore;
        if (line.GateTotal < lineMin)
        {
            return "line-score " + DimLineScore.FormatValue(line.GateTotal) + "<" + DimLineScore.FormatValue(lineMin) + " " + line.FormatFactors() + " short " + DimLineScore.FormatValue(lineMin - line.GateTotal) + " (clash not counted) pair " + pair.FormatFactors();
        }

        return null;
    }

    private readonly record struct Join(DimLine? Line, string Kind, string Why, string? Oppose = null)
    {
        public static Join Rejected(string why) => new(null, string.Empty, why);
    }

    private static (DimPairScore BasePair, double FacesShare) CalculateBasePairScore(DimLine left, DimLine right, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        MergeFrame pair = MergeFrame.Create(left, right);

        double rooms = DimPairScore.RoomsShare(left.Rooms.Count > 0, right.Rooms.Count > 0, SharesRoom(left, right));
        double shift = DimPairScore.ShiftShare(left.HasOpposingShift(right));
        double facesShare = DimPairScore.SharedFacesShare(left.ReferenceFaces, right.ReferenceFaces);
        PlanWallAxes.WallCoverage wallBetween = PlanWallAxes.MeasureWallsBetween(pair.Frame.Span, pair.ItemSpan, walls);
        double centerDistanceMm = UnitManager.FootToWholeMm(PlanarMath.DistanceXy(left.CenterPoint, right.CenterPoint));
        DimPairScore basePair = DimPairScore.Calculate(rooms, shift) with
        {
            Overlap = DimPairScore.OverlapShare(pair.AlongOverlap, pair.ItemLength),
            Collinearity = DimPairScore.CollinearityShare(UnitManager.FootToWholeMm(-pair.AlongOverlap)),
            Inputs = "Rooms(" + FormatRoomsInput(left, right) + ") Overlap(" + UnitManager.FootToWholeMm(Math.Max(0, pair.AlongOverlap)) + "/" + UnitManager.FootToWholeMm(pair.ItemLength)
                + " mm of the shorter) Shift(opposing=" + left.HasOpposingShift(right) + ") Collinearity(along gap "
                + UnitManager.FootToWholeMm(Math.Max(0, -pair.AlongOverlap)) + " mm) WallBetween(" + wallBetween.Describe() + ") Duplicates(reference faces " + left.ReferenceAlongFt.Count + "/" + right.ReferenceAlongFt.Count + ") Center(distance " + centerDistanceMm + " mm)",
            WallBetween = wallBetween.Score,
            Duplicates = DimPairScore.DuplicatesShare(ReferencePlaced(left, left), ReferencePlaced(right, left)),
            Center = DimPairScore.CenterShare(centerDistanceMm),
        };
        return (basePair, facesShare);
    }

    private static DimPairScore CompletePairScore(DimPairScore basePair, double facesShare, DimLine left, DimLine right, SupportUsage supportUsage)
    {
        (double supportShare, string supportDetails) = supportUsage.MeasureSharedSupports(left, right);
        return basePair with
        {
            Common = DimPairScore.CommonShare(facesShare, supportShare),
            CommonDetails = "faces=" + DimLineScore.FormatValue(facesShare) + " bonus=" + DimLineScore.FormatValue(supportShare) + " " + supportDetails,
        };
    }

    private static string FormatRoomsInput(DimLine left, DimLine right)
        => "#" + left.TraceId + " [" + DimLineSnapshots.FormatRoomIds(left) + "] vs #" + right.TraceId + " [" + DimLineSnapshots.FormatRoomIds(right) + "], shared=" + SharesRoom(left, right);

    // Позиции граней line вдоль оси frame, мм, по возрастанию; проекция та же, что у DimLine.ProjectInto.
    // Линия без владельцев граней даёт default: её грани сравниваются только по расстоянию (FaceDuplicates.CanPair).
    private static FaceDuplicates.Placed[] ReferencePlaced(DimLine line, DimLine frame)
    {
        bool owned = line.ReferenceOwners.Count == line.ReferenceAlongFt.Count;
        var placed = new FaceDuplicates.Placed[line.ReferenceAlongFt.Count];
        for (int k = 0; k < placed.Length; k++)
        {
            double feet = line.ReferenceAlongFt[k];
            double mm = UnitManager.FootToMm(ReferenceEquals(line, frame)
                ? feet
                : SegmentMergePredicate.ProjectInto(frame.Direction, frame.ShiftNormal, line.Direction, line.ShiftNormal, feet, feet, line.PerpOffset).AlongMin);
            placed[k] = new(mm, owned ? line.ReferenceOwners[k] : default);
        }

        Array.Sort(placed, static (a, b) => a.Mm.CompareTo(b.Mm));
        return placed;
    }

    internal readonly record struct JoinOption(int Head, int Partner, int MinTraceId, int MaxTraceId, DimLine Line, string Kind, DimPairScore Pair, string? Oppose = null)
    {
        public DimLineScore Score => Line.Score!.Value;

        public double Total => Score.Total + Pair.Total;
    }

    // Winner = largest line + pair score. Options within DimLineScoreTieShare of it are equal: the shift normal decides, then the lowest result geometry (independent of input order), then the smallest parent TraceIds.
    internal static JoinOption? SelectBestMerge(List<JoinOption> options)
    {
        List<JoinOption> tied = BestByTotal(options, static option => option.Total);
        if (tied.Count == 0)
        {
            return null;
        }

        int normal = tied.Max(static option => option.Line.ShiftScore);
        return tied
            .Where(option => option.Line.ShiftScore == normal)
            .OrderBy(static option => option.Line.PerpOffset)
            .ThenBy(static option => option.Line.AlongMin)
            .ThenBy(static option => option.Line.AlongMax)
            .ThenBy(static option => option.MinTraceId)
            .ThenBy(static option => option.MaxTraceId)
            .First();
    }

    internal static List<T> BestByTotal<T>(IReadOnlyList<T> items, Func<T, double> total)
    {
        if (items.Count == 0)
        {
            return [];
        }

        double best = items.Max(total);
        return [.. items.Where(item => best - total(item) < DimensionThresholds.DimLineScoreTieShare || total(item) == best)];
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

        var active = new List<DimLine>(lines.Count);
        for (int i = 0; i < lines.Count; i++)
        {
            if (alive[i])
            {
                active.Add(lines[i]);
            }
        }

        return active;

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

        bool distinctAxes = Math.Abs(pair.Frame.PerpOffset - pair.ItemPerpOffset) > SegmentMergePredicate.AlmostEqualTolerance;
        if (smallRoom && RoomMergePair.CompareSmallRoomPriority(pair.Frame, pair.Item) == 0 && (distinctAxes || pair.AlongOverlap > 0))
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
        bool any = false;
        string why = string.Empty;
        foreach (double perp in RoomMergePair.EnumeratePlanAxisOffsets(pair, walls))
        {
            RoomLineCornerJoin.AxisSpan axis = pair.CreateSpanAtOffset(perp);
            if (RoomMergePair.GetPlanAxisRejectionReason(pair, axis, walls, own) is string miss)
            {
                why += (why.Length == 0 ? string.Empty : "; ") + "axis " + DimLineLogText.FormatFeetAsWholeMm(perp) + " [" + miss + "]";
                continue;
            }

            any = true;
            yield return new Join(BuildMergedLine(pair, axis), kind, string.Empty);
            yield return new Join(BuildMergedLine(pair, axis.Reversed), kind, string.Empty);
        }

        if (any)
        {
            yield break;
        }

        if (allowShift)
        {
            foreach (int side in new[] { 1, -1 })
            {
                (RoomLineCornerJoin.AxisSpan? shifted, string? miss) = RoomMergePair.TryShiftPlanAxis(pair, middle, walls, own, side);
                if (shifted is RoomLineCornerJoin.AxisSpan axis)
                {
                    yield return new Join(BuildMergedLine(pair, axis), kind + " shift", string.Empty);
                    yield return new Join(BuildMergedLine(pair, axis.Reversed), kind + " shift", string.Empty);
                    any = true;
                }
                why += miss is null ? string.Empty : ", shift " + miss;
            }
            if (any)
            {
                yield break;
            }
        }

        yield return Join.Rejected(why);
    }

    // Every axis and normal a pair may merge on, with the merge score (no crossings or pair gates).
    internal static List<DimLine> ScoreMergeOptions(DimLine left, DimLine right, DimLineContext context)
        => [.. TryJoin(context.PrepareAndScoreMergedLine(left), context.PrepareAndScoreMergedLine(right), context.GapWalls, context.Own, shift: true)
            .Select(join => ScoreMergedLine(join, context).Line)
            .OfType<DimLine>()];

    private static Join ScoreMergedLine(Join join, DimLineContext context)
        => join.Line is DimLine built ? join with { Line = context.PrepareAndScoreMergedLine(WithPerimeterWallAxes(built, context.GapWalls)) } : join;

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

        var merged = new DimLine(direction, shiftNormal, alongMin, alongMax, perp, DimLine.UnionRooms(frame, item))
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
            CrossingFaceReferences = [.. frame.CrossingFaceReferences.Union(item.CrossingFaceReferences)],
            CornerFaceReferences = [.. frame.CornerFaceReferences.Union(item.CornerFaceReferences)],
            Oppose = oppose ?? (frame.Oppose ?? item.Oppose),
        };
        // Со сдвинутой линией результат получает нормаль, выбранную счётом; без сдвига остаётся только пара NoShift.
        return frame.NoShift && item.NoShift ? merged.WithoutShift() : merged;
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
