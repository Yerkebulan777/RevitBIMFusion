using AutoDimensionModule.Services;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelGeometry
{
    private const double Tolerance = 1e-9;

    internal static bool Conflicts(LabelCandidate first, LabelCandidate second) =>
        Conflicts(first, second, first.Envelope, second.Envelope);

    internal static bool Conflicts(LabelCandidate first, LabelCandidate second, XyBox firstEnvelope, XyBox secondEnvelope)
    {
        if (!firstEnvelope.Expand(Tolerance).Intersects(secondEnvelope))
        {
            return false;
        }

        if (first.Frame.Intersects(second.Frame))
        {
            return true;
        }

        if (!first.HasLeader || !second.HasLeader)
        {
            return false;
        }

        LabelPoint? sharedOrigin = first.Origin == second.Origin ? first.Origin : null;
        return LeadersConflict(first.Origin, first.Elbow, second.Origin, second.Elbow, sharedOrigin)
            || LeadersConflict(first.Origin, first.Elbow, second.Elbow, second.End, sharedOrigin)
            || LeadersConflict(first.Elbow, first.End, second.Origin, second.Elbow, sharedOrigin)
            || LeadersConflict(first.Elbow, first.End, second.Elbow, second.End, sharedOrigin);
    }

    internal static int CountConflicts(IReadOnlyList<LabelCandidate> labels, Func<int, LabelCandidate, int> obstacleHits) =>
        FindConflictPairs(labels, obstacleHits).Count;

    internal static List<(int A, int B)> FindConflictPairs(IReadOnlyList<LabelCandidate> labels, Func<int, LabelCandidate, int> obstacleHits)
    {
        var pairs = new List<(int A, int B)>();
        // Конверты считаются один раз; проход по MinX отсекает пары, которые Conflicts отверг бы первой проверкой.
        XyBox[] envelopes = [.. labels.Select(static label => label.Envelope)];
        int[] order = [.. Enumerable.Range(0, labels.Count).OrderBy(i => envelopes[i].MinX)];
        for (int p = 0; p < order.Length; p++)
        {
            int i = order[p];
            double reach = envelopes[i].MaxX + (2 * Tolerance);
            for (int q = p + 1; q < order.Length && envelopes[order[q]].MinX <= reach; q++)
            {
                int j = order[q];
                (int a, int b) = i < j ? (i, j) : (j, i);
                if (Conflicts(labels[a], labels[b], envelopes[a], envelopes[b]))
                {
                    pairs.Add((a, b));
                }
            }
        }

        for (int i = 0; i < labels.Count; i++)
        {
            for (int hits = obstacleHits(i, labels[i]); hits > 0; hits--)
            {
                pairs.Add((i, -1));
            }
        }

        return pairs;
    }

    internal static string FormatLabelName(int traceId, LayoutLabel label) =>
        "#" + traceId + "@" + Math.Round(UnitManager.FootToMm(label.Origin.Dot(label.Along))).ToString(System.Globalization.CultureInfo.InvariantCulture);

    internal static string DescribePlacement(LayoutLabel label, LabelCandidate snapshot, LabelCandidate chosen) =>
        $"default {DescribePositionOffsets(label, snapshot.Position)} -> {DescribePositionOffsets(label, chosen.Position)} row {chosen.Row} step {chosen.Step} side {chosen.Side}";

    internal static ConflictReport BuildConflictReport(
        IReadOnlyList<LayoutLabel> labels,
        IReadOnlyList<LabelCandidate> snapshots,
        IReadOnlyList<LabelCandidate> final,
        Func<int, LabelCandidate, int> obstacleHits,
        Func<int, int> traceOf,
        Func<int, bool> placed,
        Func<int, IReadOnlyList<LabelObstacle>> obstaclesOf,
        IReadOnlyList<LabelTrace>? traces)
    {
        string[] names = [.. labels.Select((label, i) => FormatLabelName(traceOf(i), label))];
        var placements = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < labels.Count; i++)
        {
            if (!placements.ContainsKey(names[i]))
            {
                placements.Add(names[i], DescribePlacement(labels[i], snapshots[i], final[i]));
            }
        }

        List<(int A, int B)> pairs = FindConflictPairs(final, obstacleHits);
        return new ConflictReport(
            DescribeConflicts(final, names, obstacleHits, pairs),
            placements,
            names,
            [.. final],
            [.. Enumerable.Range(0, labels.Count).Select(placed)],
            [.. Enumerable.Range(0, labels.Count).Select(obstaclesOf)],
            [.. labels],
            [.. Enumerable.Range(0, labels.Count).Select(i => traces is not null && i < traces.Count ? traces[i] : null)])
        { IndexedPairs = pairs };
    }

    internal static string[] DescribeChainCountDifferences(IEnumerable<string> forecastNames, IEnumerable<string> factNames)
    {
        Dictionary<string, int> forecast = CountByChain(forecastNames), fact = CountByChain(factNames);
        return [.. forecast.Keys.Union(fact.Keys)
            .Where(chain => GetChainCount(forecast, chain) != GetChainCount(fact, chain))
            .OrderBy(static chain => chain, StringComparer.Ordinal)
            .Select(chain => chain + " " + GetChainCount(forecast, chain) + "→" + GetChainCount(fact, chain))];

        static Dictionary<string, int> CountByChain(IEnumerable<string> names) =>
            names.GroupBy(static name => name.Substring(0, name.IndexOf('@'))).ToDictionary(static group => group.Key, static group => group.Count());

        static int GetChainCount(Dictionary<string, int> counts, string chain) => counts.TryGetValue(chain, out int count) ? count : 0;
    }

    internal static string[] FindLabelsPlacedOnlyInForecast(ConflictReport forecast, ConflictReport fact)
    {
        var lines = new List<string>();
        foreach ((int i, int f) in MatchLabels(forecast, fact))
        {
            if (!forecast.Placed[i] || fact.Placed[f])
            {
                continue;
            }

            LabelCandidate planned = forecast.Final[i];
            string[] labels = [.. Enumerable.Range(0, fact.Names.Length)
                .Where(j => j != f && Conflicts(planned, fact.Final[j]))
                .Select(j => fact.Names[j] + (fact.Placed[j] ? string.Empty : " (not placed)"))];
            string obstacles = LabelTrace.DescribeObstacles(planned.Frame, fact.Obstacles[f]);
            lines.Add(forecast.Names[i] + " " + LabelTrace.DescribeSlot(planned)
                + ": fact labels " + (labels.Length == 0 ? "none" : string.Join(", ", labels))
                + "; obstacles " + (obstacles.Length == 0 ? "none" : obstacles)
                + "; fact reject in this slot: " + DescribeSlotRejection(fact, f, planned)
                + "; rank forecast " + FormatCandidateRank(forecast, i) + ", fact " + FormatCandidateRank(fact, f)
                + "; in room forecast " + DescribeRoomMembership(forecast.Inputs[i], planned) + ", fact " + DescribeRoomMembership(fact.Inputs[f], planned));
        }

        return [.. lines];
    }

    internal static (int Count, string[] Lines) DescribeInputDifferences(ConflictReport forecast, ConflictReport fact, int max)
    {
        var lines = new List<(int Rank, string Line)>();
        foreach ((int i, int f) in MatchLabels(forecast, fact))
        {
            string planned = DescribeInputs(forecast, i), actual = DescribeInputs(fact, f);
            if (planned != actual)
            {
                lines.Add((forecast.Traces[i]?.Rank ?? int.MaxValue, forecast.Names[i] + ": forecast " + planned + "; fact " + actual));
            }
        }

        return (lines.Count, [.. lines.OrderBy(static line => line.Rank).Take(max).Select(static line => line.Line)]);
    }

    internal static (int Count, string[] Lines) DescribePlacementDifferences(ConflictReport forecast, ConflictReport fact, int max)
    {
        var lines = new List<(int Rank, string Line)>();
        foreach ((int i, int f) in MatchLabels(forecast, fact))
        {
            LabelCandidate planned = forecast.Final[i], actual = fact.Final[f];
            if (forecast.Placed[i] == fact.Placed[f]
                && planned.Row == actual.Row && planned.Step == actual.Step && planned.Side == actual.Side
                // Forecast coordinates round through millimetres to 0.001 mm before returning to feet.
                && (planned.Position - actual.Position).Length <= 0.001 / 304.8)
            {
                continue;
            }

            string before = forecast.Placed[i] ? DescribePlacement(forecast.Inputs[i], LabelCandidates.CreateDefaultCandidate(forecast.Inputs[i]), planned) : "not placed";
            string after = fact.Placed[f] ? DescribePlacement(fact.Inputs[f], LabelCandidates.CreateDefaultCandidate(fact.Inputs[f]), actual) : "not placed";
            lines.Add((forecast.Traces[i]?.Rank ?? int.MaxValue,
                forecast.Names[i] + ": rank forecast " + FormatCandidateRank(forecast, i) + ", fact " + FormatCandidateRank(fact, f)
                + "; forecast " + before + "; fact " + after
                + "; position delta, mm " + UnitManager.FootToMm((actual.Position - planned.Position).Length, 9).ToString("G9", System.Globalization.CultureInfo.InvariantCulture)
                + "; inputs delta, mm: " + DescribeGeometryDifference(forecast.Inputs[i], fact.Inputs[f])
                + "; fact reject in forecast slot: " + DescribeSlotRejection(fact, f, planned)));
        }

        return (lines.Count, [.. lines.OrderBy(static line => line.Rank).Take(max).Select(static line => line.Line)]);
    }

    private static string DescribeGeometryDifference(LayoutLabel forecast, LayoutLabel fact)
    {
        double[] values = [(fact.Origin - forecast.Origin).Length, (fact.DefaultPosition - forecast.DefaultPosition).Length,
            fact.Length - forecast.Length, fact.Width - forecast.Width, fact.Height - forecast.Height,
            fact.BottomPad - forecast.BottomPad, fact.GlyphLift - forecast.GlyphLift];
        return "origin/text/length/width/height/bottom/lift "
            + string.Join("/", values.Select(static value => UnitManager.FootToMm(value, 9).ToString("G9", System.Globalization.CultureInfo.InvariantCulture)));
    }

    private static IEnumerable<(int Forecast, int Fact)> MatchLabels(ConflictReport forecast, ConflictReport fact)
    {
        var factIndexes = new Dictionary<string, Queue<int>>(StringComparer.Ordinal);
        for (int j = 0; j < fact.Names.Length; j++)
        {
            if (!factIndexes.TryGetValue(fact.Names[j], out Queue<int>? queue))
            {
                factIndexes.Add(fact.Names[j], queue = new Queue<int>());
            }

            queue.Enqueue(j);
        }

        for (int i = 0; i < forecast.Names.Length; i++)
        {
            if (factIndexes.TryGetValue(forecast.Names[i], out Queue<int>? matches) && matches.Count > 0)
            {
                yield return (i, matches.Dequeue());
            }
        }
    }

    private static string DescribeSlotRejection(ConflictReport report, int index, LabelCandidate planned)
    {
        string slot = LabelTrace.DescribeSlot(planned);
        if (report.Traces[index]?.Slots?.FirstOrDefault(item => LabelTrace.DescribeSlot(item.Candidate) == slot) is not { Candidate: not null } rejection)
        {
            return "slot not checked";
        }

        return rejection.Blocker < 0 ? "obstacle " + LabelTrace.DescribeObstacles(rejection.Candidate.Frame, report.Obstacles[index])
            : "label " + report.Names[rejection.Blocker] + " (rank " + FormatCandidateRank(report, rejection.Blocker) + ", result " + (report.Placed[rejection.Blocker] ? LabelTrace.DescribeSlot(report.Final[rejection.Blocker]) : "not placed") + ")";
    }

    private static string DescribeInputs(ConflictReport report, int i)
    {
        LabelRole role = report.Traces[i]?.Role ?? default;
        LayoutLabel label = report.Inputs[i];
        string room = label.StaysInRoom is null ? "none" : label.StaysInRoom == LayoutLabel.AnyPoint ? "any" : "own";
        return "rank " + FormatCandidateRank(report, i)
            + ", role " + role.Kind + " along=" + role.AlongPreference + " on line " + role.LineDirections + (role.IgnoresRoom ? " ignore-room" : string.Empty)
            + (role.GroupEdge ? " group-edge" : string.Empty) + (role.StackGroupId > 0 ? " stack" : string.Empty)
            + ", room " + room + (label.HasRoomAlong ? " along " + label.RoomAlong : string.Empty)
            + ", obstacles " + report.Obstacles[i].Count;
    }

    private static string FormatCandidateRank(ConflictReport report, int i) => report.Traces[i]?.Rank is int rank and >= 0 ? rank.ToString(System.Globalization.CultureInfo.InvariantCulture) : "none";

    private static string DescribeRoomMembership(LayoutLabel label, LabelCandidate planned) =>
        label.StaysInRoom is not { } stays ? "no room" : stays(planned.Frame.Center) ? "yes" : "no";

    private static string DescribePositionOffsets(LayoutLabel label, LabelPoint position)
    {
        LabelPoint offset = position - label.Origin;
        return UnitManager.FootToMm(offset.Dot(label.Along)).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "/"
            + UnitManager.FootToMm(offset.Dot(label.Normal)).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
    }

    internal static string[] DescribeConflicts(IReadOnlyList<LabelCandidate> labels, IReadOnlyList<string> names, Func<int, LabelCandidate, int> obstacleHits, IReadOnlyList<(int A, int B)>? pairs = null) =>
        [.. (pairs ?? FindConflictPairs(labels, obstacleHits))
            .Select(pair => pair.B < 0 ? names[pair.A] + "×obstacle"
                : string.CompareOrdinal(names[pair.A], names[pair.B]) <= 0 ? names[pair.A] + "×" + names[pair.B]
                : names[pair.B] + "×" + names[pair.A])
            .OrderBy(static name => name, StringComparer.Ordinal)];

    internal static (string[] OnlyFirst, string[] OnlySecond) CompareConflictSets(IEnumerable<string> first, IEnumerable<string> second)
    {
        var left = first.GroupBy(static name => name).ToDictionary(static group => group.Key, static group => group.Count());
        var only = new List<string>();
        foreach (string name in second)
        {
            if (left.TryGetValue(name, out int count) && count > 0)
            {
                left[name] = count - 1;
            }
            else
            {
                only.Add(name);
            }
        }

        string[] onlyFirst = [.. left.Where(static pair => pair.Value > 0).SelectMany(static pair => Enumerable.Repeat(pair.Key, pair.Value)).OrderBy(static name => name, StringComparer.Ordinal)];
        return (onlyFirst, [.. only.OrderBy(static name => name, StringComparer.Ordinal)]);
    }

    internal static int CountObstacleHits(LabelQuad frame, IEnumerable<LabelQuad> obstacles) => obstacles.Count(frame.Intersects);

    internal static LabelQuad CreateDimensionLineQuad(double alongMinMm, double alongMaxMm, double perpMm, double dx, double dy, double overhangMm = 0)
    {
        double totalHalfLengthMm = ((alongMaxMm - alongMinMm) / 2.0) + overhangMm;
        double midAlongMm = (alongMinMm + alongMaxMm) / 2.0;
        LabelPoint center = (new LabelPoint(dx, dy) * UnitManager.MmToFoot(midAlongMm)) + (new LabelPoint(-dy, dx) * UnitManager.MmToFoot(perpMm));
        return new LabelQuad(center, new LabelPoint(dx, dy), UnitManager.MmToFoot(totalHalfLengthMm), UnitManager.MmToFoot(LabelLayoutConfig.DimensionLineHalfThicknessMm));
    }

    internal static LabelQuad CreateDimensionLineQuad(LabelPoint mid, LabelPoint direction, double halfLengthFt, double overhangFt = 0) =>
        new(mid, direction, halfLengthFt + overhangFt, UnitManager.MmToFoot(LabelLayoutConfig.DimensionLineHalfThicknessMm));

    internal static int CountDimensionLineHits(int ownChainId, LabelCandidate candidate, IReadOnlyList<ChainDimensionLine>? chainLines)
    {
        if (chainLines is null || chainLines.Count == 0)
        {
            return 0;
        }

        int hits = 0;
        for (int i = 0; i < chainLines.Count; i++)
        {
            ChainDimensionLine line = chainLines[i];
            if (line.ChainId == ownChainId && candidate.Row == 0 && candidate.Side > 0)
            {
                continue;
            }

            if (candidate.Frame.Intersects(line.Frame))
            {
                hits++;
            }
        }

        return hits;
    }

    internal static bool SegmentsIntersect(LabelPoint firstStart, LabelPoint firstEnd, LabelPoint secondStart, LabelPoint secondEnd)
    {
        if (!XyBox.FromCorners(firstStart.X, firstStart.Y, firstEnd.X, firstEnd.Y).Expand(Tolerance)
            .Overlaps(XyBox.FromCorners(secondStart.X, secondStart.Y, secondEnd.X, secondEnd.Y).Expand(Tolerance)))
        {
            return false;
        }

        int firstSide = GetOrientationSign(firstStart, firstEnd, secondStart);
        int secondSide = GetOrientationSign(firstStart, firstEnd, secondEnd);
        int thirdSide = GetOrientationSign(secondStart, secondEnd, firstStart);
        int fourthSide = GetOrientationSign(secondStart, secondEnd, firstEnd);
        if (firstSide == 0 && IsPointOnSegment(secondStart, firstStart, firstEnd))
        {
            return true;
        }

        if (secondSide == 0 && IsPointOnSegment(secondEnd, firstStart, firstEnd))
        {
            return true;
        }

        if (thirdSide == 0 && IsPointOnSegment(firstStart, secondStart, secondEnd))
        {
            return true;
        }

        if (fourthSide == 0 && IsPointOnSegment(firstEnd, secondStart, secondEnd))
        {
            return true;
        }

        return firstSide * secondSide < 0 && thirdSide * fourthSide < 0;
    }

    private static bool LeadersConflict(LabelPoint firstStart, LabelPoint firstEnd, LabelPoint secondStart, LabelPoint secondEnd, LabelPoint? sharedOrigin)
    {
        if (!SegmentsIntersect(firstStart, firstEnd, secondStart, secondEnd))
        {
            return false;
        }

        if (sharedOrigin is not { } origin)
        {
            return true;
        }

        if ((firstStart != origin && firstEnd != origin) || (secondStart != origin && secondEnd != origin))
        {
            return true;
        }

        LabelPoint firstOther = firstStart == origin ? firstEnd : firstStart;
        LabelPoint secondOther = secondStart == origin ? secondEnd : secondStart;
        if (firstOther == origin || secondOther == origin)
        {
            return false;
        }

        return GetOrientationSign(origin, firstOther, secondOther) == 0 && (firstOther - origin).Dot(secondOther - origin) > 0;
    }

    private static int GetOrientationSign(LabelPoint start, LabelPoint end, LabelPoint point)
    {
        LabelPoint direction = end - start;
        LabelPoint relative = point - start;
        double cross = (direction.X * relative.Y) - (direction.Y * relative.X);
        double tolerance = Tolerance * Math.Max(1, direction.Length);
        return cross > tolerance ? 1 : cross < -tolerance ? -1 : 0;
    }

    private static bool IsPointOnSegment(LabelPoint point, LabelPoint start, LabelPoint end) =>
        point.X >= Math.Min(start.X, end.X) - Tolerance
        && point.X <= Math.Max(start.X, end.X) + Tolerance
        && point.Y >= Math.Min(start.Y, end.Y) - Tolerance
        && point.Y <= Math.Max(start.Y, end.Y) + Tolerance;
}

internal sealed record ConflictReport(
    string[] Pairs,
    IReadOnlyDictionary<string, string> Labels,
    string[] Names,
    LabelCandidate[] Final,
    bool[] Placed,
    IReadOnlyList<LabelObstacle>[] Obstacles,
    LayoutLabel[] Inputs,
    LabelTrace?[] Traces)
{
    internal List<(int A, int B)> IndexedPairs { get; init; } = [];
    internal static ConflictReport Empty { get; } = new([], new Dictionary<string, string>(), [], [], [], [], [], []);
}
