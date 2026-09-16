using System.Diagnostics;

namespace AutoDimensionModule.Services.TextLayout;
// Production-solver: bounded search. OR-Tools/Z3 не подключаются без успешного spike.
internal static class LabelGroupSolver
{
    private const int AllObjectives = 8;
    private const int NumericObjectives = 7;

    private readonly struct CandidateSet
    {
        private readonly ulong _lo;
        private readonly ulong _hi;

        private CandidateSet(ulong lo, ulong hi)
        {
            _lo = lo;
            _hi = hi;
        }

        internal static CandidateSet None => default;

        internal static CandidateSet All(int count)
        {
            if (count <= 0)
            {
                return None;
            }

            if (count > 64)
            {
                int high = Math.Min(count - 64, 64);
                ulong hi = high == 64 ? ~0UL : (1UL << high) - 1;
                return new(~0UL, hi);
            }

            ulong lo = count == 64 ? ~0UL : (1UL << count) - 1;
            return new(lo, 0);
        }

        internal bool Contains(int bit)
        {
            if ((uint)bit >= 128)
            {
                return false;
            }

            return bit < 64 ? ((_lo >> bit) & 1UL) != 0 : ((_hi >> (bit - 64)) & 1UL) != 0;
        }

        internal CandidateSet With(int bit)
        {
            if (bit < 64)
            {
                return new(_lo | (1UL << bit), _hi);
            }

            return new(_lo, _hi | (1UL << (bit - 64)));
        }

        internal CandidateSet Intersect(CandidateSet other) => new(_lo & other._lo, _hi & other._hi);

        internal bool IsEmpty => _lo == 0 && _hi == 0;
    }

    private readonly record struct Cost(int Unresolved, int OppositeSide, int PhaseB, int MovedFit, double MaxDistance, double TotalDistance, double LeaderLength, double AlongShift, int OccupiedRows, string TieBreak) : IComparable<Cost>
    {
        internal Cost Add(Cost other) => new(
            Unresolved + other.Unresolved,
            OppositeSide + other.OppositeSide,
            PhaseB + other.PhaseB,
            MovedFit + other.MovedFit,
            Math.Max(MaxDistance, other.MaxDistance),
            TotalDistance + other.TotalDistance,
            LeaderLength + other.LeaderLength,
            AlongShift + other.AlongShift,
            0,
            string.Empty);

        internal Cost WithTail(int occupiedRows, string tieBreak) => this with { OccupiedRows = occupiedRows, TieBreak = tieBreak };

        // Числовой префикс целевой функции: сравнивается до OccupiedRows и TieBreak.
        internal int CompareNumeric(Cost other)
        {
            int order = Unresolved.CompareTo(other.Unresolved);
            if (order != 0)
            {
                return order;
            }

            order = OppositeSide.CompareTo(other.OppositeSide);
            if (order != 0)
            {
                return order;
            }

            order = PhaseB.CompareTo(other.PhaseB);
            if (order != 0)
            {
                return order;
            }

            order = MovedFit.CompareTo(other.MovedFit);
            if (order != 0)
            {
                return order;
            }

            order = MaxDistance.CompareTo(other.MaxDistance);
            if (order != 0)
            {
                return order;
            }

            order = TotalDistance.CompareTo(other.TotalDistance);
            if (order != 0)
            {
                return order;
            }

            order = LeaderLength.CompareTo(other.LeaderLength);
            return order != 0 ? order : AlongShift.CompareTo(other.AlongShift);
        }

        public int CompareTo(Cost other)
        {
            int order = CompareNumeric(other);
            if (order != 0)
            {
                return order;
            }

            order = OccupiedRows.CompareTo(other.OccupiedRows);
            if (order != 0)
            {
                return order;
            }

            string leftKey = TieBreak ?? string.Empty;
            string rightKey = other.TieBreak ?? string.Empty;
            return string.CompareOrdinal(leftKey, rightKey);
        }
    }

    private sealed class Search
    {
        private readonly IReadOnlyList<IReadOnlyList<LabelCandidate>> _candidates;
        private readonly Stopwatch _watch;
        private readonly TimeSpan _timeLimit;
        private readonly long _nodeLimit;
        private readonly CandidateSet[, ] _domains;
        private readonly CandidateSet[]? [] _compatible;
        private readonly bool[]? [] _computed;
        private readonly int _choiceCap;
        private readonly Cost[][] _costs;
        private readonly int[][] _order;
        private readonly int[] _choices;
        private int[] _bestChoices = [];
        private Cost _bestCost;
        private long _visitedNodes;
        private bool _timeLimited;
        private bool _resourceLimited;
        private int _maxOpposite = int.MaxValue;
        private int _maxPhaseB = int.MaxValue;
        private bool _stopOnPreference;
        private bool _preferenceMet;
        private bool _preferredPossible = true;
        private bool _phaseAPossible = true;
        private bool _preferredSubsetExhausted;
        private bool _phaseASubsetExhausted;
        internal Search(IReadOnlyList<IReadOnlyList<LabelCandidate>> candidates, TimeSpan timeLimit, long nodeLimit)
        {
            _watch = Stopwatch.StartNew();
            _candidates = candidates;
            _timeLimit = timeLimit;
            _nodeLimit = nodeLimit;
            int count = candidates.Count;
            int choiceCap = 1;
            for (int i = 0; i < count; i++)
            {
                choiceCap = Math.Max(choiceCap, candidates[i].Count);
            }

            _domains = new CandidateSet[count + 1, count];
            _choiceCap = choiceCap;
            _compatible = new CandidateSet[count * choiceCap][];
            _computed = new bool[count * choiceCap][];
            _choices = new int[count];
            _costs = new Cost[count][];
            _order = new int[count][];
            Initialize();
        }

        internal LabelSolveResult Run(int[]? initialChoices)
        {
            SetIncumbent(initialChoices);
            ProvePreferences();
            OptimizeRemainder();
            return Complete();
        }

        private void Initialize()
        {
            for (int label = 0; label < _candidates.Count; label++)
            {
                int count = _candidates[label].Count;
                _domains[0, label] = CandidateSet.All(count);
                _choices[label] = -1;
                _costs[label] = new Cost[count];
                _order[label] = new int[count];
                for (int choice = 0; choice < count; choice++)
                {
                    _costs[label][choice] = FromCandidate(_candidates[label][choice]);
                    _order[label][choice] = choice;
                }

                Cost[] costs = _costs[label];
                Array.Sort(_order[label], (first, second) =>
                {
                    int order = costs[first].CompareTo(costs[second]);
                    return order != 0 ? order : first.CompareTo(second);
                });

                bool hasPreferred = false;
                bool hasPhaseA = false;
                for (int choice = 0; choice < count; choice++)
                {
                    if (costs[choice].OppositeSide == 0)
                    {
                        hasPreferred = true;
                        if (costs[choice].PhaseB == 0)
                        {
                            hasPhaseA = true;
                        }
                    }
                }

                _preferredPossible &= hasPreferred;
                _phaseAPossible &= hasPhaseA;
            }
        }

        private void ProvePreferences()
        {
            if (Prove(maxOpposite: 0, maxPhaseB: int.MaxValue))
            {
                _ = Prove(maxOpposite: 0, maxPhaseB: 0);
            }
        }

        private bool Prove(int maxOpposite, int maxPhaseB)
        {
            _maxOpposite = maxOpposite;
            _maxPhaseB = maxPhaseB;
            _stopOnPreference = true;
            _preferenceMet = MeetsBound(_bestCost, maxOpposite, maxPhaseB) && _bestChoices.Length == _candidates.Count;
            if (_preferenceMet || BudgetExpired())
            {
                return _preferenceMet;
            }

            ResetChoices();
            Visit(0, default);
            bool exhausted = !_preferenceMet && !_timeLimited && !_resourceLimited;
            if (maxPhaseB == 0)
            {
                _phaseASubsetExhausted = exhausted;
            }
            else
            {
                _preferredSubsetExhausted = exhausted;
            }

            return _preferenceMet;
        }

        private void OptimizeRemainder()
        {
            if (BudgetExpired())
            {
                return;
            }

            _stopOnPreference = false;
            _preferenceMet = false;
            _maxOpposite = _preferredPossible && !_preferredSubsetExhausted && _bestChoices.Length == _candidates.Count && _bestCost.OppositeSide == 0
                ? 0
                : int.MaxValue;
            _maxPhaseB = _maxOpposite == 0 && _phaseAPossible && !_phaseASubsetExhausted && _bestCost.PhaseB == 0
                ? 0
                : int.MaxValue;
            ResetChoices();
            Visit(0, default);
        }

        private void ResetChoices()
        {
            for (int label = 0; label < _choices.Length; label++)
            {
                _choices[label] = -1;
            }
        }

        private static bool MeetsBound(Cost cost, int maxOpposite, int maxPhaseB) =>
            cost.OppositeSide <= maxOpposite && cost.PhaseB <= maxPhaseB;

        private bool Allowed(Cost cost) => cost.OppositeSide <= _maxOpposite && cost.PhaseB <= _maxPhaseB;

        private void SetIncumbent(int[]? choices)
        {
            if (choices is null || choices.Length != _candidates.Count)
            {
                return;
            }

            for (int label = 0; label < choices.Length; label++)
            {
                if (choices[label] < 0 || choices[label] >= _candidates[label].Count)
                {
                    return;
                }

                for (int previous = 0; previous < label; previous++)
                {
                    if (LabelGeometry.Blocks(_candidates[label][choices[label]], _candidates[previous][choices[previous]]))
                    {
                        return;
                    }
                }
            }

            LabelCandidate[] chosen = Map(choices);
            _bestChoices = (int[])choices.Clone();
            _bestCost = LayoutCost(chosen);
        }

        private bool BudgetExpired()
        {
            if (_timeLimited || _resourceLimited)
            {
                return true;
            }

            if (_watch.Elapsed >= _timeLimit)
            {
                _timeLimited = true;
                return true;
            }

            if (_visitedNodes >= _nodeLimit)
            {
                _resourceLimited = true;
                return true;
            }

            return false;
        }

        private void Visit(int depth, Cost cost)
        {
            if (_preferenceMet || BudgetExpired())
            {
                return;
            }

            _visitedNodes++;
            if (depth == _candidates.Count)
            {
                // Хвост стоимости (OccupiedRows, TieBreak) считается только при равенстве числового префикса.
                if (_bestChoices.Length == 0 || cost.CompareNumeric(_bestCost) <= 0)
                {
                    LabelCandidate[] chosen = Map(_choices);
                    Cost complete = cost.WithTail(OccupiedRows(chosen), TieBreak(chosen));
                    if (_bestChoices.Length == 0 || complete.CompareTo(_bestCost) < 0)
                    {
                        _bestChoices = (int[])_choices.Clone();
                        _bestCost = complete;
                    }
                }

                if (_stopOnPreference && MeetsBound(cost, _maxOpposite, _maxPhaseB))
                {
                    _preferenceMet = true;
                }

                return;
            }

            int label = SelectLabel(depth, cost);
            if (label < 0)
            {
                return;
            }

            CandidateSet domain = _domains[depth, label];
            Cost[] labelCosts = _costs[label];
            foreach (int choice in _order[label])
            {
                if (!domain.Contains(choice) || !Allowed(labelCosts[choice]))
                {
                    continue;
                }

                if (_preferenceMet || BudgetExpired())
                {
                    return;
                }

                _choices[label] = choice;
                if (NarrowDomains(depth, label, choice))
                {
                    Cost next = cost.Add(labelCosts[choice]);
                    Visit(depth + 1, next);
                }

                _choices[label] = -1;
            }
        }

        private int SelectLabel(int depth, Cost cost)
        {
            int selected = -1;
            int minimumCount = int.MaxValue;
            for (int label = 0; label < _candidates.Count; label++)
            {
                if (_choices[label] >= 0)
                {
                    continue;
                }

                int count = 0;
                int opposite = int.MaxValue;
                int phaseB = int.MaxValue;
                int movedFit = int.MaxValue;
                double distance = double.MaxValue;
                double total = double.MaxValue;
                double leader = double.MaxValue;
                double shift = double.MaxValue;
                CandidateSet domain = _domains[depth, label];
                Cost[] labelCosts = _costs[label];
                for (int choice = 0; choice < labelCosts.Length; choice++)
                {
                    Cost candidate = labelCosts[choice];
                    if (!domain.Contains(choice) || !Allowed(candidate))
                    {
                        continue;
                    }

                    count++;
                    opposite = Math.Min(opposite, candidate.OppositeSide);
                    phaseB = Math.Min(phaseB, candidate.PhaseB);
                    movedFit = Math.Min(movedFit, candidate.MovedFit);
                    distance = Math.Min(distance, candidate.MaxDistance);
                    total = Math.Min(total, candidate.TotalDistance);
                    leader = Math.Min(leader, candidate.LeaderLength);
                    shift = Math.Min(shift, candidate.AlongShift);
                }

                if (count == 0)
                {
                    return -1;
                }

                var lower = new Cost(0, opposite, phaseB, movedFit, distance, total, leader, shift, 0, string.Empty);
                cost = cost.Add(lower);
                if (count >= minimumCount)
                {
                    continue;
                }

                selected = label;
                minimumCount = count;
            }

            return _bestChoices.Length > 0 && cost.CompareTo(_bestCost) >= 0 ? -1 : selected;
        }

        private bool NarrowDomains(int depth, int label, int choice)
        {
            for (int other = 0; other < _candidates.Count; other++)
            {
                if (_choices[other] >= 0)
                {
                    continue;
                }

                CandidateSet allowed = CompatibleChoices(label, choice, other);
                if (_timeLimited || _resourceLimited)
                {
                    return false;
                }

                CandidateSet remaining = _domains[depth, other].Intersect(allowed);
                if (remaining.IsEmpty)
                {
                    return false;
                }

                _domains[depth + 1, other] = remaining;
            }

            return true;
        }

        private CandidateSet CompatibleChoices(int label, int choice, int other)
        {
            int row = (label * _choiceCap) + choice;
            CandidateSet[]? allowedRow = _compatible[row];
            if (allowedRow is null)
            {
                _compatible[row] = allowedRow = new CandidateSet[_candidates.Count];
                _computed[row] = new bool[_candidates.Count];
            }

            bool[] computedRow = _computed[row]!;
            if (computedRow[other])
            {
                return allowedRow[other];
            }

            CandidateSet allowed = CandidateSet.None;
            LabelCandidate candidate = _candidates[label][choice];
            IReadOnlyList<LabelCandidate> pool = _candidates[other];
            for (int otherChoice = 0; otherChoice < pool.Count; otherChoice++)
            {
                if (BudgetExpired())
                {
                    return CandidateSet.None;
                }

                if (!LabelGeometry.Blocks(candidate, pool[otherChoice]))
                {
                    allowed = allowed.With(otherChoice);
                }
            }

            allowedRow[other] = allowed;
            computedRow[other] = true;
            return allowed;
        }

        private LabelSolveResult Complete()
        {
            bool hasSolution = _bestChoices.Length == _candidates.Count;
            bool searchComplete = !_timeLimited && !_resourceLimited;
            int proven = 0;
            bool preferencesUnproven = false;
            string unprovenReason = string.Empty;
            if (hasSolution)
            {
                bool preferredDisproven = !_preferredPossible || _preferredSubsetExhausted || searchComplete;
                bool phaseADisproven = !_phaseAPossible || _phaseASubsetExhausted || searchComplete;
                proven = searchComplete ? AllObjectives : ProvenPrefix(_bestCost, preferredDisproven, phaseADisproven);
                bool oppositeUnproven = _bestCost.OppositeSide > 0 && !preferredDisproven;
                bool phaseBUnproven = _bestCost.PhaseB > 0 && _bestCost.OppositeSide == 0 && !phaseADisproven;
                preferencesUnproven = oppositeUnproven || phaseBUnproven;
                if (preferencesUnproven)
                {
                    unprovenReason = DescribeUnproven(Chosen(), proven, ResolveStatus(hasSolution, searchComplete), _visitedNodes, _candidates.Count);
                }
            }

            LabelSolveStatus status = ResolveStatus(hasSolution, searchComplete);
            return new LabelSolveResult(_bestChoices, status, _visitedNodes, proven, preferencesUnproven, unprovenReason, ReasonFrom(status, hasSolution));
        }

        private LabelCandidate[] Map(int[] choices)
        {
            var chosen = new LabelCandidate[choices.Length];
            for (int i = 0; i < choices.Length; i++)
            {
                chosen[i] = _candidates[i][choices[i]];
            }

            return chosen;
        }

        private LabelCandidate[] Chosen() => Map(_bestChoices);

        private LabelSolveStatus ResolveStatus(bool hasSolution, bool searchComplete)
        {
            if (searchComplete)
            {
                return hasSolution ? LabelSolveStatus.Optimal : LabelSolveStatus.UnresolvedCandidateSet;
            }

            if (_timeLimited)
            {
                return hasSolution ? LabelSolveStatus.FeasibleTimeLimited : LabelSolveStatus.UnresolvedTimeLimit;
            }

            return hasSolution ? LabelSolveStatus.Feasible : LabelSolveStatus.UnresolvedResourceLimit;
        }
    }

    private static Cost FromCandidate(LabelCandidate candidate)
    {
        int oppositeSide = candidate.Side < 0 ? 1 : 0;
        bool terminal = candidate.Kind == LabelKind.TerminalShort;
        int phaseB = terminal && candidate.Phase != 0 ? 1 : 0;
        double alongShift = Math.Abs(candidate.AlongShift);
        double distance = candidate.DistanceFromDefault;
        return new Cost(0, oppositeSide, phaseB, candidate.MovedFit, distance, distance, candidate.LeaderLength, alongShift, 0, string.Empty);
    }

    internal static int ComparePreference(LabelCandidate left, LabelCandidate right)
    {
        int order = FromCandidate(left).CompareTo(FromCandidate(right));
        return order != 0 ? order : string.CompareOrdinal(left.CandidateKey, right.CandidateKey);
    }

    internal static int CompareLayouts(IReadOnlyList<LabelCandidate> left, IReadOnlyList<LabelCandidate> right) =>
        LayoutCost(left).CompareTo(LayoutCost(right));

    private static Cost LayoutCost(IReadOnlyList<LabelCandidate> chosen)
    {
        Cost cost = default;
        for (int i = 0; i < chosen.Count; i++)
        {
            cost = cost.Add(FromCandidate(chosen[i]));
        }

        return cost.WithTail(OccupiedRows(chosen), TieBreak(chosen));
    }

    internal static int OccupiedRows(IReadOnlyList<LabelCandidate> chosen)
    {
        var items = new List<(int Chain, int Sequence, int Side, int Row)>(chosen.Count);
        for (int i = 0; i < chosen.Count; i++)
        {
            LabelCandidate candidate = chosen[i];
            if (candidate.Kind == LabelKind.Fit)
            {
                continue;
            }

            items.Add((candidate.ChainId, candidate.Sequence, candidate.Side, candidate.Row));
        }

        items.Sort((left, right) =>
        {
            int chain = left.Chain.CompareTo(right.Chain);
            return chain != 0 ? chain : left.Sequence.CompareTo(right.Sequence);
        });

        int total = 0;
        int start = 0;
        for (int i = 1; i <= items.Count; i++)
        {
            if (i < items.Count && items[i].Chain == items[i - 1].Chain && items[i].Sequence == items[i - 1].Sequence + 1)
            {
                continue;
            }

            int unique = 0;
            for (int j = start; j < i; j++)
            {
                bool seen = false;
                for (int previous = start; previous < j; previous++)
                {
                    if (items[previous].Side == items[j].Side && items[previous].Row == items[j].Row)
                    {
                        seen = true;
                        break;
                    }
                }

                if (!seen)
                {
                    unique++;
                }
            }

            total += unique;
            start = i;
        }

        return total;
    }

    internal static string TieBreak(IReadOnlyList<LabelCandidate> chosen)
    {
        var pairs = new (string Text, string Candidate)[chosen.Count];
        for (int i = 0; i < chosen.Count; i++)
        {
            LabelCandidate candidate = chosen[i];
            pairs[i] = (candidate.TextKey, candidate.CandidateKey);
        }

        Array.Sort(pairs, (left, right) => string.CompareOrdinal(left.Text, right.Text));
        var keys = new string[pairs.Length];
        for (int i = 0; i < pairs.Length; i++)
        {
            keys[i] = pairs[i].Candidate;
        }

        return string.Join("\n", keys);
    }

    private static int ProvenPrefix(Cost cost, bool preferredDisproven, bool phaseADisproven)
    {
        if (cost.OppositeSide == 0)
        {
            if (cost.PhaseB == 0)
            {
                return ProvenNumericPrefix(cost);
            }

            return phaseADisproven ? 2 : 1;
        }

        return preferredDisproven ? 2 : 0;
    }

    private static int ProvenNumericPrefix(Cost cost)
    {
        if (cost.OppositeSide != 0)
        {
            return 0;
        }

        if (cost.PhaseB != 0)
        {
            return 1;
        }

        if (cost.MovedFit != 0)
        {
            return 2;
        }

        if (cost.MaxDistance != 0)
        {
            return 3;
        }

        if (cost.TotalDistance != 0)
        {
            return 4;
        }

        if (cost.LeaderLength != 0)
        {
            return 5;
        }

        if (cost.AlongShift != 0)
        {
            return 6;
        }

        if (cost.OccupiedRows != 0)
        {
            return 7;
        }

        return NumericObjectives;
    }

    internal static bool HasUnprovenPreferences(IReadOnlyList<LabelCandidate> chosen, int provenPrefix)
    {
        for (int i = 0; i < chosen.Count; i++)
        {
            LabelCandidate candidate = chosen[i];
            bool opposite = candidate.Side < 0;
            bool phaseB = candidate.Kind == LabelKind.TerminalShort && candidate.Phase != 0;
            if (opposite && provenPrefix < 1)
            {
                return true;
            }

            if (phaseB && provenPrefix < 2)
            {
                return true;
            }
        }

        return false;
    }

    internal static string DescribeUnproven(
        IReadOnlyList<LabelCandidate> chosen,
        int provenPrefix,
        LabelSolveStatus status,
        long visitedNodes,
        int groupSize)
    {
        bool opposite = false;
        bool phaseB = false;
        for (int i = 0; i < chosen.Count; i++)
        {
            LabelCandidate candidate = chosen[i];
            opposite |= candidate.Side < 0;
            phaseB |= candidate.Kind == LabelKind.TerminalShort && candidate.Phase != 0;
        }

        bool limited = status is LabelSolveStatus.FeasibleTimeLimited
            or LabelSolveStatus.UnresolvedTimeLimit
            or LabelSolveStatus.UnresolvedResourceLimit;
        string why = opposite && provenPrefix < 1
            ? "OppositeSide выбран, допустимость preferred side не доказана"
            : "PhaseB выбран, допустимость Phase A на preferred side не доказана";
        return $"SearchStatus={status}; size={groupSize}; VisitedNodes={visitedNodes}; limited={limited}; OppositeSide={(opposite ? 1 : 0)}; PhaseB={(phaseB ? 1 : 0)}; ProvenObjectivePrefix={provenPrefix}; {why}.";
    }

    internal static LabelSolveResult Solve(IReadOnlyList<IReadOnlyList<LabelCandidate>> candidates, int[]? initialChoices, TimeSpan timeLimit, long nodeLimit)
    {
        if (candidates.Count == 0)
        {
            return new LabelSolveResult([], LabelSolveStatus.Optimal, 0, AllObjectives);
        }

        if (candidates.Count > LabelLayoutConfig.SmallGroupSize)
        {
            return new LabelSolveResult([], LabelSolveStatus.InvalidInput, 0, RejectReason: LabelRejectReason.CandidateLimit);
        }

        foreach (IReadOnlyList<LabelCandidate> choices in candidates)
        {
            if (choices.Count == 0)
            {
                return new LabelSolveResult([], LabelSolveStatus.UnresolvedCandidateSet, 0, RejectReason: LabelRejectReason.NoCandidate);
            }

            if (choices.Count > LabelLayoutConfig.MaxCandidatesPerLabel)
            {
                return new LabelSolveResult([], LabelSolveStatus.InvalidInput, 0, RejectReason: LabelRejectReason.CandidateLimit);
            }
        }

        return new Search(candidates, timeLimit, nodeLimit).Run(initialChoices);
    }

    internal static LabelRejectReason ReasonFrom(LabelSolveStatus status, bool hasSolution = false)
    {
        return status switch
        {
            LabelSolveStatus.UnresolvedTimeLimit => LabelRejectReason.TimeLimit,
            LabelSolveStatus.FeasibleTimeLimited => hasSolution ? LabelRejectReason.None : LabelRejectReason.TimeLimit,
            LabelSolveStatus.UnresolvedResourceLimit => LabelRejectReason.NodeLimit,
            LabelSolveStatus.UnresolvedCandidateSet => LabelRejectReason.PairConflict,
            LabelSolveStatus.InvalidInput => LabelRejectReason.CandidateLimit,
            _ => LabelRejectReason.None,
        };
    }
}
