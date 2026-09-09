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
    }

    private const int InitialCandidates = 16;
    private const int ExpandedCandidates = 48;
    private const int GroupSize = 24;
    private const long MaxPreparationChecks = 1000000;
    internal static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<IReadOnlyList<LabelBox>> obstacles, TimeSpan searchBudget)
    {
        var batch = new Batch(labels, searchBudget);
        if (labels.Count == 0)
        {
            return new LabelLayoutResult(batch.Placements, 0, 0, 0);
        }

        if (!Prepare(batch, obstacles))
        {
            return new LabelLayoutResult(batch.Placements, labels.Count, 1, 0);
        }

        var groups = Group(batch);
        if (groups == null)
        {
            return new LabelLayoutResult(batch.Placements, labels.Count, 1, 0);
        }

        var unresolved = 0;
        foreach (var group in groups)
        {
            var choices = PlaceGroup(batch, group);
            if (choices == null)
            {
                unresolved += group.Count;
                continue;
            }

            for (var i = 0; i < group.Count; i++)
            {
                batch.Placements[group[i]] = batch.Candidates[group[i]][choices[i]];
            }
        }

        return new LabelLayoutResult(batch.Placements, unresolved, batch.Limited, batch.Nodes);
    }

    private static bool Prepare(Batch batch, IReadOnlyList<IReadOnlyList<LabelBox>> obstacles)
    {
        var shifts = Spread(batch.Labels);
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

            var candidates = LabelCandidates.Build(label, shifts[i], ExpandedCandidates);
            var valid = new List<LabelCandidate>(ExpandedCandidates);
            var fallback = LabelCandidates.Default(label);
            var envelope = fallback.Envelope;
            foreach (var candidate in candidates)
            {
                envelope = envelope.Union(candidate.Envelope);
                var clear = index.Visit(candidate.Envelope, id =>
                {
                    batch.Checks++;
                    return batch.Checks <= MaxPreparationChecks && !LabelGeometry.IntersectsObstacle(candidate, fixedBoxes[id]);
                });
                if (clear)
                {
                    valid.Add(candidate);
                }

                if (batch.Checks > MaxPreparationChecks || batch.Preparation.ElapsedMilliseconds > 500)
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

    private static double[] Spread(IReadOnlyList<LayoutLabel> labels)
    {
        var shifts = new double[labels.Count];
        var order = Enumerable.Range(0, labels.Count).OrderBy(i => labels[i].ChainId).ThenBy(i => labels[i].Sequence).ThenBy(i => labels[i].Id).ToArray();
        var run = new List<int>();
        foreach (var index in order)
        {
            var label = labels[index];
            if (run.Count > 0 && (labels[run[0]].ChainId != label.ChainId || label.Length >= label.Width))
            {
                SpreadRun(labels, run, shifts);
                run.Clear();
            }

            if (label.Length < label.Width)
            {
                run.Add(index);
            }
        }

        SpreadRun(labels, run, shifts);
        return shifts;
    }

    private static void SpreadRun(IReadOnlyList<LayoutLabel> labels, List<int> run, double[] shifts)
    {
        if (run.Count < 2)
        {
            return;
        }

        run.Sort((left, right) => labels[left].Origin.Dot(labels[left].Along).CompareTo(labels[right].Origin.Dot(labels[left].Along)));
        var first = labels[run[0]];
        var coordinate = first.Origin.Dot(first.Along);
        var totalShift = 0.0;
        for (var i = 1; i < run.Count; i++)
        {
            var previous = labels[run[i - 1]];
            var current = labels[run[i]];
            var minimumGap = ((previous.Width + current.Width) * 0.5) + (Math.Max(previous.Height, current.Height) * 0.4);
            var original = current.Origin.Dot(first.Along);
            coordinate = Math.Max(coordinate + minimumGap, original);
            shifts[run[i]] = coordinate - original;
            totalShift += shifts[run[i]];
        }

        var recenter = totalShift / run.Count;
        foreach (var index in run)
        {
            shifts[index] -= recenter;
        }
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
            if (!complete || batch.Preparation.ElapsedMilliseconds > 500)
            {
                return null;
            }

            index.Add(i, batch.Envelopes[i]);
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

    private static int[]? PlaceGroup(Batch batch, List<int> group)
    {
        var options = new IReadOnlyList<LabelCandidate>[group.Count];
        for (var i = 0; i < group.Count; i++)
        {
            options[i] = batch.Candidates[group[i]];
        }

        var initial = Greedy(options, batch.Labels[group[0]].Height);
        if (group.Count == 1)
        {
            return initial;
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
                return initial;
            }
        }

        if (group.Count > GroupSize)
        {
            return ImproveLarge(batch, group, initial);
        }

        if (batch.Remaining <= TimeSpan.Zero)
        {
            batch.Limited++;
            return initial;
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
        var groupBudget = TimeSpan.FromMilliseconds(30);
        batch.Remaining = viewRemaining < groupBudget ? viewRemaining : groupBudget;
        var available = batch.Remaining;
        var first = Solve(batch, limitedOptions, seed);
        var result = first ?? Solve(batch, options, initial);
        var spent = available - batch.Remaining;
        batch.Remaining = viewRemaining - spent;
        return result;
    }

    private static int[]? Greedy(IReadOnlyList<IReadOnlyList<LabelCandidate>> options, double height)
    {
        var choices = new int[options.Count];
        var chosen = new LabelCandidate[options.Count];
        var index = new LabelSpatialIndex(height * 8);
        for (var i = 0; i < options.Count; i++)
        {
            var found = false;
            for (var j = 0; j < options[i].Count; j++)
            {
                var candidate = options[i][j];
                if (!index.Visit(candidate.Envelope, other => !LabelGeometry.Conflicts(candidate, chosen[other])))
                {
                    continue;
                }

                choices[i] = j;
                chosen[i] = candidate;
                index.Add(i, candidate.Envelope);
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

    private static int[]? Solve(Batch batch, IReadOnlyList<IReadOnlyList<LabelCandidate>> options, int[]? seed)
    {
        if (batch.Remaining <= TimeSpan.Zero)
        {
            return seed;
        }

        var budget = batch.Remaining < TimeSpan.FromMilliseconds(30) ? batch.Remaining : TimeSpan.FromMilliseconds(30);
        var timer = Stopwatch.StartNew();
        var result = LabelGroupSolver.Solve(options, seed, budget, 100000);
        batch.Remaining -= timer.Elapsed;
        batch.Nodes += result.VisitedNodes;
        if (result.Status != LabelSolveStatus.Optimal)
        {
            batch.Limited++;
        }

        return result.Choices.Length == options.Count ? result.Choices : seed;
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

        return choices;
    }

    private static IReadOnlyList<LabelCandidate>[] LocalOptions(Batch batch, List<int> group, int[] choices, int start)
    {
        var count = Math.Min(GroupSize, group.Count - start);
        var fixedCandidates = new LabelCandidate[group.Count];
        var index = new LabelSpatialIndex(batch.Labels[group[0]].Height * 8);
        for (var i = 0; i < group.Count; i++)
        {
            if (i >= start && i < start + count)
            {
                continue;
            }

            var id = group[i];
            var candidate = choices[i] < 0 ? batch.Defaults[id] : batch.Candidates[id][choices[i]];
            fixedCandidates[i] = candidate;
            index.Add(i, candidate.Envelope);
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

                if (index.Visit(candidate.Envelope, other => !LabelGeometry.Conflicts(candidate, fixedCandidates[other])))
                {
                    valid.Add(candidate);
                }
            }

            options[i] = valid;
        }

        return options;
    }
}