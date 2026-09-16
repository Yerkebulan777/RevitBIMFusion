using System.Diagnostics;

namespace AutoDimensionModule.Services.TextLayout;
// Production-solver: bounded search. OR-Tools/Z3 не подключаются без успешного spike.
internal static class LabelGroupSolver
{
    private readonly record struct Cost(double Offset, int MovedFit, double LeaderLength, double AlongShift) : IComparable<Cost>
    {
        internal Cost Add(Cost other) => new(Math.Max(Offset, other.Offset), MovedFit + other.MovedFit, LeaderLength + other.LeaderLength, AlongShift + other.AlongShift);
        public int CompareTo(Cost other)
        {
            int order = Offset.CompareTo(other.Offset);
            if (order != 0)
            {
                return order;
            }

            order = MovedFit.CompareTo(other.MovedFit);
            if (order != 0)
            {
                return order;
            }

            order = LeaderLength.CompareTo(other.LeaderLength);
            return order != 0 ? order : AlongShift.CompareTo(other.AlongShift);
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
        private bool _limited;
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
            Visit(0, default);
            LabelSolveStatus status = _limited ? _bestChoices.Length == 0 ? LabelSolveStatus.Limited : LabelSolveStatus.Feasible : _bestChoices.Length == 0 ? LabelSolveStatus.Infeasible : LabelSolveStatus.Optimal;
            return new LabelSolveResult(_bestChoices, status, _visitedNodes);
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
                    LabelCandidate candidate = _candidates[label][choice];
                    _costs[label][choice] = new Cost(candidate.Offset, candidate.MovedFit, candidate.LeaderLength, Math.Abs(candidate.AlongShift));
                    _order[label][choice] = choice;
                }

                Cost[] costs = _costs[label];
                Array.Sort(_order[label], (first, second) =>
                {
                    int order = costs[first].CompareTo(costs[second]);
                    return order != 0 ? order : first.CompareTo(second);
                });
            }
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
                    if (LabelGeometry.Conflicts(_candidates[label][choices[label]], _candidates[previous][choices[previous]]))
                    {
                        return;
                    }
                }

                cost = cost.Add(_costs[label][choices[label]]);
            }

            _bestChoices = (int[])choices.Clone();
            _bestCost = cost;
        }

        private bool BudgetExpired()
        {
            if (_limited)
            {
                return true;
            }

            _limited = _watch.Elapsed >= _timeLimit || _visitedNodes >= _nodeLimit;
            return _limited;
        }

        private void Visit(int depth, Cost cost)
        {
            if (BudgetExpired())
            {
                return;
            }

            _visitedNodes++;
            if (depth == _candidates.Count)
            {
                if (_bestChoices.Length == 0 || cost.CompareTo(_bestCost) < 0)
                {
                    _bestChoices = (int[])_choices.Clone();
                    _bestCost = cost;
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
                if ((_domains[depth, label] & (1UL << choice)) == 0)
                {
                    continue;
                }

                if (BudgetExpired())
                {
                    return;
                }

                _choices[label] = choice;
                if (NarrowDomains(depth, label, choice))
                {
                    Visit(depth + 1, cost.Add(_costs[label][choice]));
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
                double offset = double.MaxValue;
                int movedFit = int.MaxValue;
                double leader = double.MaxValue;
                double shift = double.MaxValue;
                for (int choice = 0; choice < _costs[label].Length; choice++)
                {
                    if ((_domains[depth, label] & (1UL << choice)) == 0)
                    {
                        continue;
                    }

                    count++;
                    Cost candidate = _costs[label][choice];
                    offset = Math.Min(offset, candidate.Offset);
                    movedFit = Math.Min(movedFit, candidate.MovedFit);
                    leader = Math.Min(leader, candidate.LeaderLength);
                    shift = Math.Min(shift, candidate.AlongShift);
                }

                if (count == 0)
                {
                    return -1;
                }

                cost = cost.Add(new Cost(offset, movedFit, leader, shift));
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
                if (_limited)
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

                if (!LabelGeometry.Conflicts(candidate, _candidates[other][otherChoice]))
                {
                    allowed |= 1UL << otherChoice;
                }
            }

            _compatible[label, choice, other] = allowed;
            _computed[label, choice, other] = true;
            return allowed;
        }
    }

    internal static LabelSolveResult Solve(IReadOnlyList<IReadOnlyList<LabelCandidate>> candidates, int[]? initialChoices, TimeSpan timeLimit, long nodeLimit)
    {
        if (candidates.Count == 0)
        {
            return new LabelSolveResult([], LabelSolveStatus.Optimal, 0);
        }

        if (candidates.Count > 24)
        {
            throw new ArgumentOutOfRangeException(nameof(candidates), "В группе допускается не более 24 подписей.");
        }

        foreach (IReadOnlyList<LabelCandidate> choices in candidates)
        {
            if (choices.Count == 0)
            {
                return new LabelSolveResult([], LabelSolveStatus.Infeasible, 0);
            }

            if (choices.Count > 48)
            {
                throw new ArgumentOutOfRangeException(nameof(candidates), "Для подписи допускается не более 48 вариантов.");
            }
        }

        return new Search(candidates, timeLimit, nodeLimit).Run(initialChoices);
    }
}