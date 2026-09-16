using System.Diagnostics;

namespace AutoDimensionModule.Services.TextLayout;
internal static class LabelBatchLayout
{
    private sealed class Batch(IReadOnlyList<LayoutLabel> labels, TimeSpan budget)
    {
        internal readonly IReadOnlyList<LayoutLabel> Labels = labels;
        internal readonly IReadOnlyList<LabelCandidate>[] Candidates = new IReadOnlyList<LabelCandidate>[labels.Count];
        internal readonly LabelCandidate[] Defaults = new LabelCandidate[labels.Count];
        internal readonly LabelBox[] Envelopes = new LabelBox[labels.Count];
        internal readonly LabelCandidate? [] Placements = new LabelCandidate? [labels.Count];
        internal readonly Stopwatch Preparation = Stopwatch.StartNew();
        internal TimeSpan Remaining = budget;
        internal long Checks;
        internal long Nodes;
        internal int Limited;
        internal bool PreferencesUnproven;
    }

    private const int InitialCandidates = LabelLayoutConfig.InitialCandidates;
    private const int ExpandedCandidates = LabelLayoutConfig.ExpandedCandidates;
    private const int GroupSize = LabelLayoutConfig.SmallGroupSize;
    private const long MaxPreparationChecks = LabelLayoutConfig.MaxPreparationChecks;
    private const int ComponentBudgetMs = LabelLayoutConfig.ComponentBudgetMs;
    private const long NodeLimit = LabelLayoutConfig.NodeLimit;
    internal static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<IReadOnlyList<LabelBox>> obstacles, TimeSpan searchBudget)
    {
        var batch = new Batch(labels, searchBudget);
        if (labels.Count == 0)
        {
            return new LabelLayoutResult(batch.Placements, 0, 0, 0, false, []);
        }

        if (!Prepare(batch, obstacles))
        {
            return new LabelLayoutResult(batch.Placements, labels.Count, 1, 0, false, UnresolvedAll(batch, LabelSolveStatus.UnresolvedResourceLimit));
        }

        var groups = Group(batch);
        if (groups == null)
        {
            return new LabelLayoutResult(batch.Placements, labels.Count, 1, 0, false, UnresolvedAll(batch, LabelSolveStatus.UnresolvedResourceLimit));
        }

        var unresolved = 0;
        var components = new List<LabelComponentPlan>(groups.Count);
        foreach (var group in groups)
        {
            var beforeUnproven = batch.PreferencesUnproven;
            var placed = PlaceGroup(batch, group);
            var chosen = new LabelCandidate?[group.Count];
            var keys = new string[group.Count];
            var unproven = !beforeUnproven && batch.PreferencesUnproven;
            if (placed.Choices == null)
            {
                unresolved += group.Count;
                for (var i = 0; i < group.Count; i++)
                {
                    keys[i] = batch.Defaults[group[i]].TextKey;
                }

                components.Add(Plan(keys, chosen, placed.Status, unproven));
                continue;
            }

            for (var i = 0; i < group.Count; i++)
            {
                chosen[i] = batch.Candidates[group[i]][placed.Choices[i]];
                batch.Placements[group[i]] = chosen[i];
                keys[i] = chosen[i]!.TextKey;
            }

            components.Add(Plan(keys, chosen, placed.Status, unproven));
        }

        return new LabelLayoutResult(batch.Placements, unresolved, batch.Limited, batch.Nodes, batch.PreferencesUnproven, components);
    }

    private static bool Prepare(Batch batch, IReadOnlyList<IReadOnlyList<LabelBox>> obstacles)
    {
        var staff = new LabelCandidate[batch.Labels.Count];
        for (var i = 0; i < batch.Labels.Count; i++)
        {
            staff[i] = LabelCandidates.Default(batch.Labels[i]);
        }

        var roles = LabelClassifier.Classify(batch.Labels);
        var pinned = LabelClassifier.PinFreeLongs(batch.Labels, roles, staff, obstacles);
        var indexes = new Dictionary<IReadOnlyList<LabelBox>, LabelSpatialIndex>();
        for (var i = 0; i < batch.Labels.Count; i++)
        {
            var label = batch.Labels[i];
            var fixedBoxes = obstacles[i];
            if (!indexes.TryGetValue(fixedBoxes, out var index))
            {
                index = new LabelSpatialIndex(label.Height * 8);
                for (var j = 0; j < fixedBoxes.Count; j++)
                {
                    index.Add(j, fixedBoxes[j]);
                }

                indexes.Add(fixedBoxes, index);
            }

            var candidates = LabelCandidates.Build(label, roles[i], pinned[i]);
            var valid = new List<LabelCandidate>(ExpandedCandidates);
            var fallback = LabelCandidates.Default(label);
            var envelope = fallback.Envelope;
            foreach (var candidate in candidates)
            {
                var clear = index.Visit(candidate.Envelope, id =>
                {
                    batch.Checks++;
                    return batch.Checks <= MaxPreparationChecks && !LabelGeometry.IntersectsObstacle(candidate, fixedBoxes[id]);
                });
                if (clear)
                {
                    valid.Add(candidate);
                    envelope = envelope.Union(candidate.Envelope);
                }

                if (batch.Checks > MaxPreparationChecks || batch.Preparation.ElapsedMilliseconds > LabelLayoutConfig.ViewBudgetMs)
                {
                    return false;
                }
            }

            batch.Candidates[i] = valid;
            batch.Defaults[i] = fallback;
            batch.Envelopes[i] = envelope;
        }

        return true;
    }

    private static List<List<int>>? Group(Batch batch)
    {
        var parents = Enumerable.Range(0, batch.Labels.Count).ToArray();
        var index = new LabelSpatialIndex(batch.Labels[0].Height * 16);
        for (var i = 0; i < parents.Length; i++)
        {
            var current = i;
            var complete = index.Visit(batch.Envelopes[i], neighbor =>
            {
                if (++batch.Checks > MaxPreparationChecks)
                {
                    return false;
                }

                var left = Root(parents, current);
                var right = Root(parents, neighbor);
                parents[left] = right;
                return true;
            });
            if (!complete || batch.Preparation.ElapsedMilliseconds > LabelLayoutConfig.ViewBudgetMs)
            {
                return null;
            }

            index.Add(i, batch.Envelopes[i]);
        }

        if (!UnionByChainOrder(batch, parents))
        {
            return null;
        }

        var groups = new Dictionary<int, List<int>>();
        for (var i = 0; i < parents.Length; i++)
        {
            var root = Root(parents, i);
            if (!groups.TryGetValue(root, out var group))
            {
                groups.Add(root, group = []);
            }

            group.Add(i);
        }

        foreach (var group in groups.Values)
        {
            group.Sort((left, right) => Compare(batch.Labels[left], batch.Labels[right]));
        }

        var ordered = groups.Values.ToList();
        ordered.Sort((left, right) => Compare(batch.Labels[left[0]], batch.Labels[right[0]]));
        return ordered;
    }

    private static bool UnionByChainOrder(Batch batch, int[] parents)
    {
        var chains = new Dictionary<int, List<int>>();
        for (var i = 0; i < batch.Labels.Count; i++)
        {
            var chainId = batch.Labels[i].ChainId;
            if (!chains.TryGetValue(chainId, out var members))
            {
                chains.Add(chainId, members = []);
            }

            members.Add(i);
        }

        foreach (var members in chains.Values)
        {
            if (members.Count < 2)
            {
                continue;
            }

            members.Sort((left, right) =>
            {
                var sequence = batch.Labels[left].Sequence.CompareTo(batch.Labels[right].Sequence);
                return sequence != 0 ? sequence : batch.Labels[left].Id.CompareTo(batch.Labels[right].Id);
            });

            var ranges = new (double Min, double Max)[members.Count];
            for (var i = 0; i < members.Count; i++)
            {
                ranges[i] = AlongRange(batch, members[i]);
            }

            for (var i = 0; i < members.Count; i++)
            {
                for (var j = i + 1; j < members.Count; j++)
                {
                    if (++batch.Checks > MaxPreparationChecks || batch.Preparation.ElapsedMilliseconds > LabelLayoutConfig.ViewBudgetMs)
                    {
                        return false;
                    }

                    if (batch.Labels[members[i]].Sequence == batch.Labels[members[j]].Sequence)
                    {
                        continue;
                    }

                    if (ranges[i].Max <= ranges[j].Min + LabelLayoutConfig.GeometryToleranceFt)
                    {
                        continue;
                    }

                    var left = Root(parents, members[i]);
                    var right = Root(parents, members[j]);
                    parents[left] = right;
                }
            }
        }

        return true;
    }

    private static (double Min, double Max) AlongRange(Batch batch, int index)
    {
        var min = batch.Defaults[index].AlongCoordinate;
        var max = min;
        foreach (var candidate in batch.Candidates[index])
        {
            min = Math.Min(min, candidate.AlongCoordinate);
            max = Math.Max(max, candidate.AlongCoordinate);
        }

        return (min, max);
    }

    private static int Root(int[] parents, int index)
    {
        while (parents[index] != index)
        {
            parents[index] = parents[parents[index]];
            index = parents[index];
        }

        return index;
    }

    private static int Compare(LayoutLabel left, LayoutLabel right)
    {
        var x = left.Origin.X.CompareTo(right.Origin.X);
        if (x != 0)
        {
            return x;
        }

        var y = left.Origin.Y.CompareTo(right.Origin.Y);
        return y != 0 ? y : left.Id.CompareTo(right.Id);
    }

    private readonly record struct GroupPlacement(int[]? Choices, LabelSolveStatus Status);

    private static GroupPlacement PlaceGroup(Batch batch, List<int> group)
    {
        var options = new IReadOnlyList<LabelCandidate>[group.Count];
        for (var i = 0; i < group.Count; i++)
        {
            options[i] = batch.Candidates[group[i]];
        }

        var initial = Greedy(options);
        if (group.Count == 1)
        {
            return new GroupPlacement(initial, initial == null ? LabelSolveStatus.UnresolvedCandidateSet : LabelSolveStatus.Feasible);
        }

        if (initial != null)
        {
            var unchanged = true;
            for (var i = 0; i < group.Count; i++)
            {
                if (options[i][initial[i]].HasLeader)
                {
                    unchanged = false;
                }
            }

            if (unchanged)
            {
                return new GroupPlacement(initial, LabelSolveStatus.Feasible);
            }
        }

        if (group.Count > GroupSize)
        {
            int[]? large = ImproveLarge(batch, group, initial);
            return new GroupPlacement(large, large == null ? LabelSolveStatus.UnresolvedSearch : LabelSolveStatus.Feasible);
        }

        if (batch.Remaining <= TimeSpan.Zero)
        {
            batch.Limited++;
            MarkUnproven(batch, options, initial);
            return new GroupPlacement(initial, initial == null ? LabelSolveStatus.UnresolvedTimeLimit : LabelSolveStatus.FeasibleTimeLimited);
        }

        var limitedOptions = new IReadOnlyList<LabelCandidate>[group.Count];
        for (var i = 0; i < group.Count; i++)
        {
            limitedOptions[i] = options[i].Take(InitialCandidates).ToArray();
        }

        var seed = initial;
        if (seed != null && seed.Any(choice => choice >= InitialCandidates))
        {
            seed = null;
        }

        var viewRemaining = batch.Remaining;
        var groupBudget = TimeSpan.FromMilliseconds(ComponentBudgetMs);
        batch.Remaining = viewRemaining < groupBudget ? viewRemaining : groupBudget;
        var available = batch.Remaining;
        var first = Search(batch, limitedOptions, seed);
        GroupPlacement placed;
        if (Complete(first, limitedOptions.Length))
        {
            placed = new GroupPlacement(first.Choices, first.Status);
        }
        else if (first.Status == LabelSolveStatus.UnresolvedCandidateSet)
        {
            var expanded = Search(batch, options, initial);
            placed = Complete(expanded, options.Length)
                ? new GroupPlacement(expanded.Choices, expanded.Status)
                : KeepIncumbent(initial, expanded.Status);
        }
        else
        {
            if (initial != null)
            {
                MarkUnproven(batch, options, initial);
            }

            placed = KeepIncumbent(initial, first.Status);
        }

        var spent = available - batch.Remaining;
        batch.Remaining = viewRemaining - spent;
        return placed;
    }

    private static GroupPlacement KeepIncumbent(int[]? initial, LabelSolveStatus status)
    {
        if (initial == null)
        {
            return new GroupPlacement(null, status);
        }

        LabelSolveStatus kept = status switch
        {
            LabelSolveStatus.UnresolvedTimeLimit => LabelSolveStatus.FeasibleTimeLimited,
            LabelSolveStatus.UnresolvedCandidateSet or LabelSolveStatus.UnresolvedResourceLimit or LabelSolveStatus.UnresolvedSearch => LabelSolveStatus.Feasible,
            _ => status,
        };
        return new GroupPlacement(initial, kept);
    }

    private static bool Complete(LabelSolveResult result, int count) => result.Choices.Length == count;

    private static int[]? Greedy(IReadOnlyList<IReadOnlyList<LabelCandidate>> options)
    {
        var choices = new int[options.Count];
        var chosen = new LabelCandidate[options.Count];
        for (var i = 0; i < options.Count; i++)
        {
            var found = false;
            for (var j = 0; j < options[i].Count; j++)
            {
                var candidate = options[i][j];
                var blocked = false;
                for (var previous = 0; previous < i; previous++)
                {
                    if (LabelGeometry.Blocks(candidate, chosen[previous]))
                    {
                        blocked = true;
                        break;
                    }
                }

                if (blocked)
                {
                    continue;
                }

                choices[i] = j;
                chosen[i] = candidate;
                found = true;
                break;
            }

            if (!found)
            {
                return null;
            }
        }

        return choices;
    }

    private static LabelSolveResult Search(Batch batch, IReadOnlyList<IReadOnlyList<LabelCandidate>> options, int[]? seed)
    {
        var budget = batch.Remaining < TimeSpan.FromMilliseconds(ComponentBudgetMs) ? batch.Remaining : TimeSpan.FromMilliseconds(ComponentBudgetMs);
        if (budget < TimeSpan.Zero)
        {
            budget = TimeSpan.Zero;
        }

        var timer = Stopwatch.StartNew();
        var result = LabelGroupSolver.Solve(options, seed, budget, NodeLimit);
        batch.Remaining -= timer.Elapsed;
        batch.Nodes += result.VisitedNodes;
        batch.PreferencesUnproven |= result.PreferencesUnproven;
        if (result.Status != LabelSolveStatus.Optimal)
        {
            batch.Limited++;
        }

        return result;
    }

    private static int[]? Solve(Batch batch, IReadOnlyList<IReadOnlyList<LabelCandidate>> options, int[]? seed)
    {
        var result = Search(batch, options, seed);
        return Complete(result, options.Count) ? result.Choices : seed;
    }

    private static int[]? ImproveLarge(Batch batch, List<int> group, int[]? initial)
    {
        var choices = initial ?? Enumerable.Repeat(-1, group.Count).ToArray();
        for (var pass = 0; pass < 2 && batch.Remaining > TimeSpan.Zero; pass++)
        {
            for (var start = 0; start < group.Count && batch.Remaining > TimeSpan.Zero; start += GroupSize)
            {
                var count = Math.Min(GroupSize, group.Count - start);
                var options = LocalOptions(batch, group, choices, start);
                int[]? seed = null;
                if (initial != null)
                {
                    seed = new int[count];
                }

                var solved = Solve(batch, options, seed);
                if (solved == null)
                {
                    continue;
                }

                for (var j = 0; j < count; j++)
                {
                    var candidate = options[j][solved[j]];
                    var source = batch.Candidates[group[start + j]];
                    for (var k = 0; k < source.Count; k++)
                    {
                        if (ReferenceEquals(source[k], candidate))
                        {
                            choices[start + j] = k;
                        }
                    }
                }
            }
        }

        batch.Limited++;
        if (choices.Any(choice => choice < 0))
        {
            return initial;
        }

        var chosen = new LabelCandidate[group.Count];
        for (int i = 0; i < group.Count; i++)
        {
            chosen[i] = batch.Candidates[group[i]][choices[i]];
        }

        batch.PreferencesUnproven |= LabelGroupSolver.HasUnprovenPreferences(chosen, 0);
        return choices;
    }

    private static void MarkUnproven(Batch batch, IReadOnlyList<IReadOnlyList<LabelCandidate>> options, int[]? choices)
    {
        if (choices == null)
        {
            return;
        }

        var chosen = new LabelCandidate[choices.Length];
        for (int i = 0; i < choices.Length; i++)
        {
            chosen[i] = options[i][choices[i]];
        }

        batch.PreferencesUnproven |= LabelGroupSolver.HasUnprovenPreferences(chosen, 0);
    }

    private static IReadOnlyList<LabelCandidate>[] LocalOptions(Batch batch, List<int> group, int[] choices, int start)
    {
        var count = Math.Min(GroupSize, group.Count - start);
        var fixedCandidates = new LabelCandidate[group.Count];
        for (var i = 0; i < group.Count; i++)
        {
            if (i >= start && i < start + count)
            {
                continue;
            }

            var id = group[i];
            fixedCandidates[i] = choices[i] < 0 ? batch.Defaults[id] : batch.Candidates[id][choices[i]];
        }

        var options = new IReadOnlyList<LabelCandidate>[count];
        for (var i = 0; i < count; i++)
        {
            var id = group[start + i];
            var valid = new List<LabelCandidate>();
            // Текущий допустимый вариант остаётся первым для начального решения.
            var current = choices[start + i];
            if (current >= 0)
            {
                valid.Add(batch.Candidates[id][current]);
            }

            foreach (var candidate in batch.Candidates[id])
            {
                if (current >= 0 && ReferenceEquals(candidate, batch.Candidates[id][current]))
                {
                    continue;
                }

                var blocked = false;
                for (var other = 0; other < group.Count; other++)
                {
                    if (other >= start && other < start + count)
                    {
                        continue;
                    }

                    if (LabelGeometry.Blocks(candidate, fixedCandidates[other]))
                    {
                        blocked = true;
                        break;
                    }
                }

                if (!blocked)
                {
                    valid.Add(candidate);
                }
            }

            options[i] = valid;
        }

        return options;
    }

    private static LabelComponentPlan Plan(string[] keys, LabelCandidate? [] chosen, LabelSolveStatus status, bool unproven)
    {
        var ordered = new string[keys.Length];
        Array.Copy(keys, ordered, keys.Length);
        Array.Sort(ordered, StringComparer.Ordinal);
        return new LabelComponentPlan(string.Join("|", ordered), keys, chosen, status, unproven);
    }

    private static IReadOnlyList<LabelComponentPlan> UnresolvedAll(Batch batch, LabelSolveStatus status)
    {
        var keys = new string[batch.Labels.Count];
        var chosen = new LabelCandidate?[batch.Labels.Count];
        for (var i = 0; i < keys.Length; i++)
        {
            keys[i] = LabelCandidates.Default(batch.Labels[i]).TextKey;
        }

        return [Plan(keys, chosen, status, false)];
    }
}