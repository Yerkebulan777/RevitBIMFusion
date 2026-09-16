using System.Diagnostics;

namespace AutoDimensionModule.Services.TextLayout;
// Production-solver: bounded search. OR-Tools/Z3 не подключаются без успешного spike.
internal static class LabelGroupSolver
{
    private const int AllObjectives = 8;
    private const int NumericObjectives = 7;

    private readonly record struct Cost(int OppositeSide, int PhaseB, int MovedFit, double MaxOffset, int StepA, double LeaderLength, double AlongShift, int OccupiedRows, string TieBreak) : IComparable<Cost>
    {
        internal Cost Add(Cost other)
        {
            int oppositeSide = OppositeSide + other.OppositeSide;
            int phaseB = PhaseB + other.PhaseB;
            int movedFit = MovedFit + other.MovedFit;
            double maxOffset = Math.Max(MaxOffset, other.MaxOffset);
            int stepA = StepA + other.StepA;
            double leaderLength = LeaderLength + other.LeaderLength;
            double alongShift = AlongShift + other.AlongShift;
            int occupiedRows = OccupiedRows + other.OccupiedRows;
            return new Cost(oppositeSide, phaseB, movedFit, maxOffset, stepA, leaderLength, alongShift, occupiedRows, string.Empty);
        }

        internal Cost WithTail(int occupiedRows, string tieBreak) => this with { OccupiedRows = occupiedRows, TieBreak = tieBreak };

        public int CompareTo(Cost other)
        {
            int order = OppositeSide.CompareTo(other.OppositeSide);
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

            order = MaxOffset.CompareTo(other.MaxOffset);
            if (order != 0)
            {
                return order;
            }

            order = StepA.CompareTo(other.StepA);
            if (order != 0)
            {
                return order;
            }

            order = LeaderLength.CompareTo(other.LeaderLength);
            if (order != 0)
            {
                return order;
            }

            order = AlongShift.CompareTo(other.AlongShift);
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
        private readonly ulong[, ] _domains;
        private readonly ulong[,, ] _compatible;
        private readonly bool[,, ] _computed;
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
            _domains = new ulong[count + 1, count];
            _compatible = new ulong[count, 48, count];
            _computed = new bool[count, 48, count];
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
                _domains[0, label] = (1UL << count) - 1;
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

        private bool Allowed(int label, int choice)
        {
            Cost cost = _costs[label][choice];
            return cost.OppositeSide <= _maxOpposite && cost.PhaseB <= _maxPhaseB;
        }

        private void SetIncumbent(int[]? choices)
        {
            if (choices is null || choices.Length != _candidates.Count)
            {
                return;
            }

            Cost cost = default;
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

                cost = cost.Add(_costs[label][choices[label]]);
            }

            int occupiedRows = OccupiedRows(choices);
            string tieBreak = TieBreak(choices);
            _bestChoices = (int[])choices.Clone();
            _bestCost = cost.WithTail(occupiedRows, tieBreak);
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
                int occupiedRows = OccupiedRows(_choices);
                string tieBreak = TieBreak(_choices);
                Cost complete = cost.WithTail(occupiedRows, tieBreak);
                if (_bestChoices.Length == 0 || complete.CompareTo(_bestCost) < 0)
                {
                    _bestChoices = (int[])_choices.Clone();
                    _bestCost = complete;
                }

                if (_stopOnPreference && MeetsBound(complete, _maxOpposite, _maxPhaseB))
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

            foreach (int choice in _order[label])
            {
                if ((_domains[depth, label] & (1UL << choice)) == 0 || !Allowed(label, choice))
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
                    Cost next = cost.Add(_costs[label][choice]);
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
                double offset = double.MaxValue;
                int stepA = int.MaxValue;
                double leader = double.MaxValue;
                double shift = double.MaxValue;
                for (int choice = 0; choice < _costs[label].Length; choice++)
                {
                    if ((_domains[depth, label] & (1UL << choice)) == 0 || !Allowed(label, choice))
                    {
                        continue;
                    }

                    count++;
                    Cost candidate = _costs[label][choice];
                    opposite = Math.Min(opposite, candidate.OppositeSide);
                    phaseB = Math.Min(phaseB, candidate.PhaseB);
                    movedFit = Math.Min(movedFit, candidate.MovedFit);
                    offset = Math.Min(offset, candidate.MaxOffset);
                    stepA = Math.Min(stepA, candidate.StepA);
                    leader = Math.Min(leader, candidate.LeaderLength);
                    shift = Math.Min(shift, candidate.AlongShift);
                }

                if (count == 0)
                {
                    return -1;
                }

                var lower = new Cost(opposite, phaseB, movedFit, offset, stepA, leader, shift, 0, string.Empty);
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

                ulong allowed = CompatibleChoices(label, choice, other);
                if (_timeLimited || _resourceLimited)
                {
                    return false;
                }

                ulong remaining = _domains[depth, other] & allowed;
                if (remaining == 0)
                {
                    return false;
                }

                _domains[depth + 1, other] = remaining;
            }

            return true;
        }

        private ulong CompatibleChoices(int label, int choice, int other)
        {
            if (_computed[label, choice, other])
            {
                return _compatible[label, choice, other];
            }

            ulong allowed = 0;
            LabelCandidate candidate = _candidates[label][choice];
            for (int otherChoice = 0; otherChoice < _candidates[other].Count; otherChoice++)
            {
                if (BudgetExpired())
                {
                    return 0;
                }

                if (!LabelGeometry.Blocks(candidate, _candidates[other][otherChoice]))
                {
                    allowed |= 1UL << otherChoice;
                }
            }

            _compatible[label, choice, other] = allowed;
            _computed[label, choice, other] = true;
            return allowed;
        }

        private int OccupiedRows(int[] choices)
        {
            var items = new (int Chain, int Sequence, LabelKind Kind, int Row)[choices.Length];
            for (int label = 0; label < choices.Length; label++)
            {
                LabelCandidate candidate = _candidates[label][choices[label]];
                items[label] = (candidate.ChainId, candidate.Sequence, candidate.Kind, candidate.Row);
            }

            Array.Sort(items, (left, right) =>
            {
                int chain = left.Chain.CompareTo(right.Chain);
                return chain != 0 ? chain : left.Sequence.CompareTo(right.Sequence);
            });

            int total = 0;
            int index = 0;
            while (index < items.Length)
            {
                if (items[index].Kind == LabelKind.Fit)
                {
                    index++;
                    continue;
                }

                int chain = items[index].Chain;
                int start = index;
                while (index < items.Length && items[index].Chain == chain && items[index].Kind != LabelKind.Fit)
                {
                    index++;
                }

                int unique = 0;
                for (int i = start; i < index; i++)
                {
                    bool seen = false;
                    for (int previous = start; previous < i; previous++)
                    {
                        if (items[previous].Row == items[i].Row)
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
            }

            return total;
        }

        private string TieBreak(int[] choices)
        {
            var pairs = new (string Text, string Candidate)[choices.Length];
            for (int label = 0; label < choices.Length; label++)
            {
                LabelCandidate candidate = _candidates[label][choices[label]];
                pairs[label] = (candidate.TextKey, candidate.CandidateKey);
            }

            Array.Sort(pairs, (left, right) => string.CompareOrdinal(left.Text, right.Text));
            var keys = new string[pairs.Length];
            for (int i = 0; i < pairs.Length; i++)
            {
                keys[i] = pairs[i].Candidate;
            }

            return string.Join("\n", keys);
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
            return new LabelSolveResult(_bestChoices, status, _visitedNodes, proven, preferencesUnproven, unprovenReason);
        }

        private LabelCandidate[] Chosen()
        {
            var chosen = new LabelCandidate[_bestChoices.Length];
            for (int i = 0; i < _bestChoices.Length; i++)
            {
                chosen[i] = _candidates[i][_bestChoices[i]];
            }

            return chosen;
        }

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
        int stepA = terminal && candidate.Phase == 0 ? candidate.Step : 0;
        double alongShift = Math.Abs(candidate.AlongShift);
        return new Cost(oppositeSide, phaseB, candidate.MovedFit, candidate.Offset, stepA, candidate.LeaderLength, alongShift, 0, string.Empty);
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

        if (cost.MaxOffset != 0)
        {
            return 3;
        }

        if (cost.StepA != 0)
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

        if (candidates.Count > 24)
        {
            return new LabelSolveResult([], LabelSolveStatus.InvalidInput, 0);
        }

        foreach (IReadOnlyList<LabelCandidate> choices in candidates)
        {
            if (choices.Count == 0)
            {
                return new LabelSolveResult([], LabelSolveStatus.UnresolvedCandidateSet, 0);
            }

            if (choices.Count > 48)
            {
                return new LabelSolveResult([], LabelSolveStatus.InvalidInput, 0);
            }
        }

        return new Search(candidates, timeLimit, nodeLimit).Run(initialChoices);
    }
}
