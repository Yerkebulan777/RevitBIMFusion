using System.Diagnostics;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;

namespace AutoDimensionModule.Services.TextLayout;
internal static class LabelBatchLayout
{
    private sealed class Batch(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<IReadOnlyList<LabelBox>> obstacles, TimeSpan budget)
    {
        internal readonly IReadOnlyList<LayoutLabel> Labels = labels;
        internal readonly IReadOnlyList<IReadOnlyList<LabelBox>> Obstacles = obstacles;
        internal readonly IReadOnlyList<LabelCandidate>[] Candidates = new IReadOnlyList<LabelCandidate>[labels.Count];
        internal readonly LabelCandidate[] Defaults = new LabelCandidate[labels.Count];
        internal readonly LabelCandidate? [] Placements = new LabelCandidate? [labels.Count];
        internal readonly GroupPlacement[] Last = new GroupPlacement[labels.Count];
        internal readonly bool[] Pinned = new bool[labels.Count];
        internal readonly LabelRole[] Roles = new LabelRole[labels.Count];
        internal readonly int[] Generated = new int[labels.Count];
        internal readonly int[] RejectedObstacle = new int[labels.Count];
        internal readonly IReadOnlyList<LabelBox>[] ObstacleRejected = new IReadOnlyList<LabelBox>[labels.Count];
        internal readonly Dictionary<IReadOnlyList<LabelBox>, LabelSpatialIndex> Indexes = [];
        internal readonly Dictionary<string, LabelCandidate>[] Created = new Dictionary<string, LabelCandidate>[labels.Count];
        internal readonly Dictionary<string, bool>[] ObstacleClear = new Dictionary<string, bool>[labels.Count];
        internal readonly Stopwatch Preparation = Stopwatch.StartNew();
        internal readonly TimeSpan Deadline = budget;
        internal TimeSpan Remaining = budget;
        internal long Checks;
        internal long Nodes;
        internal int Limited;
        internal bool PreferencesUnproven;

        internal TimeSpan Available
        {
            get
            {
                TimeSpan remaining = Deadline - Preparation.Elapsed;
                return Remaining < remaining ? Remaining : remaining;
            }
        }
    }

    private const int InitialCandidates = LabelLayoutConfig.InitialCandidates;
    private const int GroupSize = LabelLayoutConfig.SmallGroupSize;
    private const long MaxPreparationChecks = LabelLayoutConfig.MaxPreparationChecks;
    private const int ComponentBudgetMs = LabelLayoutConfig.ComponentBudgetMs;
    private const long NodeLimit = LabelLayoutConfig.NodeLimit;
    internal static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<IReadOnlyList<LabelBox>> obstacles, TimeSpan searchBudget)
    {
        var batch = new Batch(labels, obstacles, searchBudget);
        if (labels.Count == 0)
        {
            return new LabelLayoutResult(batch.Placements, 0, 0, 0, false, []);
        }

        // WHY: hang still leaves a start marker on disk before Fill/PlaceGroup
        var logger = LogManager.ResolveLogger();
        void Log(string message) => logger.Write(DateTime.Now, LogLevel.Information, nameof(LabelBatchLayout), message, null);

        Log("Layout: " + labels.Count + " labels, budget " + searchBudget.TotalMilliseconds.ToString("F0") + " ms");
        Classify(batch);
        List<List<int>>? groups = null;
        foreach (var range in LabelSearchRange.Stages)
        {
            bool first = groups is null;
            if (!first && !HasUnresolved(batch))
            {
                break;
            }

            Log(range.Name + " start");
            var phase = Stopwatch.StartNew();
            long checksBefore = batch.Checks;
            if (!FillCandidates(batch, range, first))
            {
                Log(range.Name + " FillCandidates " + phase.ElapsedMilliseconds + "ms, " + (batch.Checks - checksBefore) + " checks (limit)");
                return PreparationLimited(batch, groups);
            }

            Log(range.Name + " FillCandidates " + phase.ElapsedMilliseconds + "ms, " + (batch.Checks - checksBefore) + " checks");
            phase.Restart();
            var next = LabelLayoutGroups.Build(batch.Labels, batch.Candidates, batch.Defaults, batch.Preparation, ref batch.Checks, batch.Deadline);
            if (next == null)
            {
                Log(range.Name + " Group limit " + phase.ElapsedMilliseconds + "ms");
                return PreparationLimited(batch, groups);
            }

            int maxSize = 0;
            int large = 0;
            for (int g = 0; g < next.Count; g++)
            {
                int size = next[g].Count;
                if (size > maxSize)
                {
                    maxSize = size;
                }

                if (size > GroupSize)
                {
                    large++;
                }
            }

            Log(range.Name + " Group " + next.Count + " groups, max " + maxSize + ", large " + large + ", " + phase.ElapsedMilliseconds + "ms");
            phase.Restart();
            long nodesBefore = batch.Nodes;
            PlaceGroups(batch, next);
            Log(range.Name + " PlaceGroups " + phase.ElapsedMilliseconds + "ms, nodes " + (batch.Nodes - nodesBefore));
            groups = next;
        }

        if (groups is null)
        {
            return PreparationLimited(batch, groups);
        }

        return Finish(batch, groups);
    }

    private static void Classify(Batch batch)
    {
        for (var i = 0; i < batch.Labels.Count; i++)
        {
            LabelCandidate staff = LabelCandidates.Default(batch.Labels[i]);
            batch.Defaults[i] = staff;
            batch.Created[i] = new Dictionary<string, LabelCandidate> { { staff.CandidateKey, staff } };
            batch.ObstacleClear[i] = [];
        }

        LabelRole[] roles = LabelClassifier.Classify(batch.Labels);
        bool[] pinned = LabelClassifier.PinFreeLongs(batch.Labels, roles, batch.Defaults, batch.Obstacles, () => batch.Available <= TimeSpan.Zero);
        for (var i = 0; i < batch.Labels.Count; i++)
        {
            batch.Roles[i] = roles[i];
            batch.Pinned[i] = pinned[i];
        }
    }

    private static bool FillCandidates(Batch batch, LabelSearchRange range, bool first)
    {
        for (var i = 0; i < batch.Labels.Count; i++)
        {
            if (batch.Available <= TimeSpan.Zero)
            {
                return false;
            }

            if (!first && batch.Pinned[i])
            {
                continue;
            }

            var label = batch.Labels[i];
            var fixedBoxes = batch.Obstacles[i];
            if (!batch.Indexes.TryGetValue(fixedBoxes, out var index))
            {
                index = LabelSpatialIndex.ForLabels(label.Height);
                for (var j = 0; j < fixedBoxes.Count; j++)
                {
                    if (batch.Available <= TimeSpan.Zero)
                    {
                        return false;
                    }

                    index.Add(j, fixedBoxes[j]);
                }

                batch.Indexes.Add(fixedBoxes, index);
            }

            var created = batch.Created[i];
            var obstacleClear = batch.ObstacleClear[i];
            var candidates = LabelCandidates.Enumerate(label, batch.Roles[i], batch.Pinned[i], range, created);
            var valid = new List<LabelCandidate>(range.CandidateCap);
            var rejectedBoxes = new List<LabelBox>(8);
            var fallback = batch.Defaults[i];
            int generated = 0;
            int rejectedObstacle = 0;
            var current = fallback;
            var currentQuad = fallback.TextQuad;
            Func<int, bool> visitor = id =>
            {
                batch.Checks++;
                return batch.Checks <= MaxPreparationChecks && batch.Available > TimeSpan.Zero
                    && !LabelGeometry.IntersectsObstacle(current, currentQuad, fixedBoxes[id]);
            };
            foreach (var candidate in candidates)
            {
                generated++;
                if (batch.Available <= TimeSpan.Zero)
                {
                    return false;
                }

                current = candidate;
                currentQuad = candidate.TextQuad;
                if (!obstacleClear.TryGetValue(candidate.CandidateKey, out bool clear))
                {
                    clear = index.Visit(candidate.Envelope, visitor);
                    if (batch.Checks > MaxPreparationChecks || batch.Available <= TimeSpan.Zero)
                    {
                        return false;
                    }

                    obstacleClear.Add(candidate.CandidateKey, clear);
                }

                if (clear)
                {
                    valid.Add(candidate);
                    if (valid.Count == range.CandidateCap)
                    {
                        break;
                    }
                }
                else
                {
                    rejectedObstacle++;
                    if (rejectedBoxes.Count < 8)
                    {
                        rejectedBoxes.Add(candidate.Box);
                    }
                }

                if (batch.Checks > MaxPreparationChecks || batch.Available <= TimeSpan.Zero)
                {
                    return false;
                }
            }

            batch.Generated[i] = generated;
            batch.RejectedObstacle[i] = rejectedObstacle;
            batch.ObstacleRejected[i] = rejectedBoxes;
            batch.Candidates[i] = valid;
        }

        return true;
    }

    private static void PlaceGroups(Batch batch, List<List<int>> groups)
    {
        foreach (var group in groups)
        {
            var placedAll = true;
            for (var i = 0; i < group.Count; i++)
            {
                if (batch.Placements[group[i]] is null)
                {
                    placedAll = false;
                    break;
                }
            }

            if (placedAll)
            {
                continue;
            }

            for (var i = 0; i < group.Count; i++)
            {
                batch.Placements[group[i]] = null;
            }

            if (group.Count > GroupSize)
            {
                LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Information, nameof(LabelBatchLayout), "PlaceGroup start size " + group.Count, null);
            }

            Assign(batch, group, PlaceGroup(batch, group));
        }
    }

    private static void Assign(Batch batch, List<int> group, GroupPlacement placed)
    {
        batch.PreferencesUnproven |= placed.PreferencesUnproven;
        for (var i = 0; i < group.Count; i++)
        {
            batch.Last[group[i]] = placed;
            if (placed.Choices == null)
            {
                batch.Placements[group[i]] = null;
                continue;
            }

            batch.Placements[group[i]] = batch.Candidates[group[i]][placed.Choices[i]];
        }
    }

    private static bool HasUnresolved(Batch batch)
    {
        for (var i = 0; i < batch.Placements.Length; i++)
        {
            if (batch.Placements[i] is null)
            {
                return true;
            }
        }

        return false;
    }

    private static LabelLayoutResult Finish(Batch batch, List<List<int>> groups)
    {
        var unresolved = 0;
        var components = new List<LabelComponentPlan>(groups.Count);
        foreach (var group in groups)
        {
            var chosen = new LabelCandidate?[group.Count];
            var keys = new string[group.Count];
            var complete = true;
            for (var i = 0; i < group.Count; i++)
            {
                chosen[i] = batch.Placements[group[i]];
                keys[i] = chosen[i]?.TextKey ?? batch.Defaults[group[i]].TextKey;
                complete &= chosen[i] is not null;
            }

            if (!complete)
            {
                unresolved += group.Count;
                for (var i = 0; i < chosen.Length; i++)
                {
                    chosen[i] = null;
                }
            }

            components.Add(Plan(keys, chosen, batch.Last[group[0]]));
        }

        return new LabelLayoutResult(batch.Placements, unresolved, batch.Limited, batch.Nodes, batch.PreferencesUnproven, components, CollectDiagnostics(batch, groups, components));
    }

    private readonly record struct GroupPlacement(
        int[]? Choices,
        LabelSolveStatus Status,
        bool PreferencesUnproven = false,
        int ProvenPrefix = 0,
        long Nodes = 0,
        string UnprovenReason = "",
        LabelRejectReason RejectReason = LabelRejectReason.None,
        double ElapsedMs = 0);

    private static GroupPlacement PlaceGroup(Batch batch, List<int> group)
    {
        var timer = Stopwatch.StartNew();
        return PlaceGroupCore(batch, group) with { ElapsedMs = timer.Elapsed.TotalMilliseconds };
    }

    private static GroupPlacement PlaceGroupCore(Batch batch, List<int> group)
    {
        var options = new IReadOnlyList<LabelCandidate>[group.Count];
        for (var i = 0; i < group.Count; i++)
        {
            options[i] = batch.Candidates[group[i]];
        }

        var initial = Greedy(batch, options);
        if (batch.Available <= TimeSpan.Zero)
        {
            batch.Limited++;
            return KeepIncumbent(options, initial, LabelSolveStatus.UnresolvedTimeLimit);
        }
        if (group.Count == 1)
        {
            return FromChoices(options, initial, initial == null ? LabelSolveStatus.UnresolvedCandidateSet : LabelSolveStatus.Feasible, 0);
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
                return FromChoices(options, initial, LabelSolveStatus.Feasible, 0);
            }
        }

        if (group.Count > GroupSize)
        {
            return ImproveLarge(batch, group, initial);
        }

        if (batch.Available <= TimeSpan.Zero)
        {
            batch.Limited++;
            return KeepIncumbent(options, initial, LabelSolveStatus.UnresolvedTimeLimit);
        }

        var limitedOptions = new IReadOnlyList<LabelCandidate>[group.Count];
        for (var i = 0; i < group.Count; i++)
        {
            var source = options[i];
            var count = Math.Min(InitialCandidates, source.Count);
            var limited = new LabelCandidate[count];
            for (var j = 0; j < count; j++)
            {
                limited[j] = source[j];
            }

            limitedOptions[i] = limited;
        }

        var seed = initial;
        if (seed != null)
        {
            for (var i = 0; i < seed.Length; i++)
            {
                if (seed[i] >= InitialCandidates)
                {
                    seed = null;
                    break;
                }
            }
        }

        var viewRemaining = batch.Remaining;
        var groupBudget = TimeSpan.FromMilliseconds(ComponentBudgetMs);
        batch.Remaining = viewRemaining < groupBudget ? viewRemaining : groupBudget;
        var available = batch.Remaining;
        var first = Search(batch, limitedOptions, seed);
        GroupPlacement placed;
        if (Complete(first, limitedOptions.Length))
        {
            placed = FromResult(limitedOptions, first);
        }
        else if (NeedsRecoverySearch(first.Status))
        {
            var expanded = Search(batch, options, initial);
            placed = Complete(expanded, options.Length)
                ? FromResult(options, expanded)
                : KeepIncumbent(options, initial, expanded.Status);
        }
        else
        {
            placed = KeepIncumbent(options, initial, first.Status);
        }

        var spent = available - batch.Remaining;
        batch.Remaining = viewRemaining - spent;
        return placed;
    }

    private static GroupPlacement KeepIncumbent(IReadOnlyList<IReadOnlyList<LabelCandidate>> options, int[]? initial, LabelSolveStatus status)
    {
        if (initial == null)
        {
            return new GroupPlacement(null, status, RejectReason: LabelLayoutDiagnostics.UnresolvedReason(options, status));
        }

        LabelSolveStatus kept = status switch
        {
            LabelSolveStatus.UnresolvedTimeLimit => LabelSolveStatus.FeasibleTimeLimited,
            LabelSolveStatus.UnresolvedCandidateSet or LabelSolveStatus.UnresolvedResourceLimit or LabelSolveStatus.UnresolvedSearch => LabelSolveStatus.Feasible,
            _ => status,
        };
        return FromChoices(options, initial, kept, 0);
    }

    private static bool NeedsRecoverySearch(LabelSolveStatus status) =>
        status is LabelSolveStatus.UnresolvedCandidateSet
            or LabelSolveStatus.UnresolvedTimeLimit
            or LabelSolveStatus.UnresolvedResourceLimit
            or LabelSolveStatus.UnresolvedSearch;

    private static bool Complete(LabelSolveResult result, int count) => result.Choices.Length == count;

    private static int[]? Greedy(Batch batch, IReadOnlyList<IReadOnlyList<LabelCandidate>> options)
    {
        var choices = new int[options.Count];
        var chosen = new LabelCandidate[options.Count];
        for (var i = 0; i < options.Count; i++)
        {
            var found = false;
            for (var j = 0; j < options[i].Count; j++)
            {
                if (batch.Available <= TimeSpan.Zero)
                {
                    return null;
                }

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
        var budget = batch.Available < TimeSpan.FromMilliseconds(ComponentBudgetMs) ? batch.Available : TimeSpan.FromMilliseconds(ComponentBudgetMs);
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

    private static GroupPlacement FromResult(IReadOnlyList<IReadOnlyList<LabelCandidate>> options, LabelSolveResult result)
    {
        if (result.Choices.Length != options.Count)
        {
            return new GroupPlacement(null, result.Status, result.PreferencesUnproven, result.ProvenObjectivePrefix, result.VisitedNodes, result.UnprovenReason, LabelLayoutDiagnostics.UnresolvedReason(options, result.Status, result.RejectReason));
        }

        return new GroupPlacement(result.Choices, result.Status, result.PreferencesUnproven, result.ProvenObjectivePrefix, result.VisitedNodes, result.UnprovenReason, result.RejectReason);
    }

    private static GroupPlacement FromChoices(
        IReadOnlyList<IReadOnlyList<LabelCandidate>> options,
        int[]? choices,
        LabelSolveStatus status,
        long nodes)
    {
        if (choices == null)
        {
            return new GroupPlacement(null, status, false, 0, nodes, RejectReason: LabelLayoutDiagnostics.UnresolvedReason(options, status));
        }

        var chosen = new LabelCandidate[choices.Length];
        for (int i = 0; i < choices.Length; i++)
        {
            chosen[i] = options[i][choices[i]];
        }

        int proven = status == LabelSolveStatus.Optimal ? 8 : 0;
        bool unproven = LabelGroupSolver.HasUnprovenPreferences(chosen, proven);
        string reason = unproven
            ? LabelGroupSolver.DescribeUnproven(chosen, proven, status, nodes, choices.Length)
            : string.Empty;
        return new GroupPlacement(choices, status, unproven, proven, nodes, reason);
    }

    private static GroupPlacement ImproveLarge(Batch batch, List<int> group, int[]? initial)
    {
        if (initial == null)
        {
            batch.Limited++;
            return new GroupPlacement(
                null,
                batch.Available <= TimeSpan.Zero ? LabelSolveStatus.UnresolvedTimeLimit : LabelSolveStatus.UnresolvedResourceLimit,
                RejectReason: batch.Available <= TimeSpan.Zero ? LabelRejectReason.TimeLimit : LabelRejectReason.NodeLimit);
        }

        var choices = (int[])initial.Clone();
        var best = Chosen(batch, group, choices);
        var status = LabelSolveStatus.Feasible;
        var unproven = false;
        int? proven = null;
        var nodes = 0L;
        var reason = string.Empty;
        for (var pass = 0; pass < 2 && batch.Available > TimeSpan.Zero; pass++)
        {
            for (var start = 0; start < group.Count && batch.Available > TimeSpan.Zero; start += GroupSize)
            {
                var count = Math.Min(GroupSize, group.Count - start);
                var (options, sourceIndexes) = LocalOptions(batch, group, choices, start);
                var result = Search(batch, options, new int[count]);
                nodes += result.VisitedNodes;
                if (result.Status is LabelSolveStatus.FeasibleTimeLimited or LabelSolveStatus.UnresolvedTimeLimit)
                {
                    status = LabelSolveStatus.FeasibleTimeLimited;
                }
                else if (result.Status == LabelSolveStatus.UnresolvedResourceLimit && status != LabelSolveStatus.FeasibleTimeLimited)
                {
                    status = result.Status;
                }

                if (!Complete(result, options.Length))
                {
                    continue;
                }

                var trial = (int[])choices.Clone();
                for (var j = 0; j < count; j++)
                {
                    trial[start + j] = sourceIndexes[j][result.Choices[j]];
                }

                if (!AssignmentValid(batch, group, trial))
                {
                    continue;
                }

                var trialChosen = Chosen(batch, group, trial);
                if (LabelGroupSolver.CompareLayouts(trialChosen, best) > 0)
                {
                    continue;
                }

                proven = proven is null
                    ? result.ProvenObjectivePrefix
                    : Math.Min(proven.Value, result.ProvenObjectivePrefix);
                unproven |= result.PreferencesUnproven;
                if (result.PreferencesUnproven && result.UnprovenReason.Length > 0)
                {
                    reason = result.UnprovenReason;
                }

                choices = trial;
                best = trialChosen;
            }
        }

        batch.Limited++;
        if (!AssignmentValid(batch, group, choices))
        {
            if (AssignmentValid(batch, group, initial))
            {
                choices = initial;
                status = LabelSolveStatus.Feasible;
            }
            else
            {
                return new GroupPlacement(null, LabelSolveStatus.UnresolvedSearch, RejectReason: LabelRejectReason.PairConflict);
            }
        }

        var chosen = Chosen(batch, group, choices);

        int provenPrefix = proven ?? 0;
        unproven |= LabelGroupSolver.HasUnprovenPreferences(chosen, provenPrefix);
        if (unproven && reason.Length == 0)
        {
            reason = LabelGroupSolver.DescribeUnproven(chosen, provenPrefix, status, nodes, group.Count);
        }

        batch.PreferencesUnproven |= unproven;
        return new GroupPlacement(choices, status, unproven, provenPrefix, nodes, reason);
    }

    private static LabelCandidate[] Chosen(Batch batch, List<int> group, int[] choices)
    {
        var chosen = new LabelCandidate[group.Count];
        for (int i = 0; i < group.Count; i++)
        {
            chosen[i] = batch.Candidates[group[i]][choices[i]];
        }

        return chosen;
    }

    private static (IReadOnlyList<LabelCandidate>[] Options, IReadOnlyList<int>[] SourceIndexes) LocalOptions(Batch batch, List<int> group, int[] choices, int start)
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
            fixedCandidates[i] = batch.Candidates[id][choices[i]];
        }

        var options = new IReadOnlyList<LabelCandidate>[count];
        var sourceIndexes = new IReadOnlyList<int>[count];
        for (var i = 0; i < count; i++)
        {
            var id = group[start + i];
            IReadOnlyList<LabelCandidate> source = batch.Candidates[id];
            int currentIndex = choices[start + i];
            LabelCandidate current = source[currentIndex];
            var valid = new List<LabelCandidate> { current };
            var indexes = new List<int> { currentIndex };
            for (var k = 0; k < source.Count; k++)
            {
                if (batch.Available <= TimeSpan.Zero)
                {
                    break;
                }

                if (k == currentIndex)
                {
                    continue;
                }

                var candidate = source[k];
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
                    indexes.Add(k);
                }
            }

            options[i] = valid;
            sourceIndexes[i] = indexes;
        }

        return (options, sourceIndexes);
    }

    private static LabelComponentPlan Plan(string[] keys, LabelCandidate? [] chosen, GroupPlacement placed)
    {
        var ordered = new string[keys.Length];
        Array.Copy(keys, ordered, keys.Length);
        Array.Sort(ordered, StringComparer.Ordinal);
        return new LabelComponentPlan(string.Join("|", ordered), keys, chosen, placed.Status, placed.PreferencesUnproven, placed.ProvenPrefix, placed.Nodes, placed.UnprovenReason, placed.RejectReason);
    }

    private static LabelLayoutResult PreparationLimited(Batch batch, List<List<int>>? groups)
    {
        groups ??= [Enumerable.Range(0, batch.Labels.Count).ToList()];
        bool timedOut = batch.Available <= TimeSpan.Zero;
        var failure = new GroupPlacement(null,
            timedOut ? LabelSolveStatus.UnresolvedTimeLimit : LabelSolveStatus.UnresolvedResourceLimit,
            RejectReason: timedOut ? LabelRejectReason.TimeLimit : LabelRejectReason.CandidateLimit);
        foreach (var group in groups)
        {
            if (group.Any(index => batch.Placements[index] is null))
            {
                Assign(batch, group, failure);
                batch.Limited++;
            }
        }

        return Finish(batch, groups);
    }

    private static bool AssignmentValid(Batch batch, List<int> group, int[] choices)
    {
        for (int i = 0; i < group.Count; i++)
        {
            LabelCandidate current = batch.Candidates[group[i]][choices[i]];
            for (int previous = 0; previous < i; previous++)
            {
                if (LabelGeometry.Blocks(current, batch.Candidates[group[previous]][choices[previous]]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static IReadOnlyList<LabelTextDiagnostic> CollectDiagnostics(Batch batch, List<List<int>> groups, IReadOnlyList<LabelComponentPlan> plans)
    {
        var records = new List<LabelTextDiagnostic>(batch.Labels.Count);
        for (int groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            List<int> group = groups[groupIndex];
            LabelComponentPlan plan = groupIndex < plans.Count ? plans[groupIndex] : plans[^1];
            GroupPlacement placed = batch.Last[group[0]];
            var neighbors = new LabelCandidate?[group.Count];
            for (int n = 0; n < group.Count; n++)
            {
                neighbors[n] = batch.Placements[group[n]];
            }

            for (int i = 0; i < group.Count; i++)
            {
                int index = group[i];
                LabelCandidate? selected = batch.Placements[index];
                IReadOnlyList<LabelCandidate> pool = batch.Candidates[index] ?? [];
                records.Add(new LabelTextDiagnostic(
                    batch.Defaults[index].TextKey,
                    batch.Roles[index].Kind,
                    batch.Generated[index],
                    batch.RejectedObstacle[index],
                    LabelLayoutDiagnostics.RejectedByLabel(pool, selected, neighbors, i),
                    selected?.CandidateKey ?? string.Empty,
                    selected?.DistanceFromDefault ?? 0,
                    selected?.Side ?? 0,
                    selected?.Row ?? 0,
                    selected?.Phase ?? 0,
                    selected?.LeaderLength ?? 0,
                    plan.ComponentKey,
                    placed.Status,
                    placed.Nodes,
                    placed.ElapsedMs,
                    selected is null ? placed.RejectReason : LabelRejectReason.None,
                    LabelLayoutDiagnostics.RejectedBoxes(batch.ObstacleRejected[index], pool, selected)));
            }
        }

        return records;
    }
}
