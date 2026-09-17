using System.Diagnostics;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using AutoDimensionModule.Services;

namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelBatchLayout
{
    private sealed class Batch(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<IReadOnlyList<LabelBox>> obstacles, TimeSpan budget)
    {
        internal readonly IReadOnlyList<LayoutLabel> Labels = labels;
        internal readonly IReadOnlyList<IReadOnlyList<LabelBox>> Obstacles = obstacles;
        internal readonly LabelCandidate[] Defaults = new LabelCandidate[labels.Count];
        internal readonly LabelCandidate? [] Placements = new LabelCandidate? [labels.Count];
        internal readonly bool[] Pinned = new bool[labels.Count];
        internal readonly LabelRole[] Roles = new LabelRole[labels.Count];
        internal readonly IReadOnlyList<LabelBox>[] ObstacleRejected = new IReadOnlyList<LabelBox>[labels.Count];
        internal readonly Dictionary<IReadOnlyList<LabelBox>, PlanXyIndex> Indexes = [];
        internal readonly Dictionary<string, LabelCandidate>[] Created = new Dictionary<string, LabelCandidate>[labels.Count];
        internal readonly bool?[] DefaultObstacleClear = new bool?[labels.Count];
        internal readonly Stopwatch Preparation = Stopwatch.StartNew();
        internal readonly TimeSpan Deadline = budget;
        internal long Checks;
        internal long PlacedConflictChecks;
        internal int OversizedObstacleCount;
        internal LabelSolveStatus Status = LabelSolveStatus.Feasible;
#if DEBUG
        internal readonly List<LabelBox> DebugRejectedBoxes = [];
#endif

        internal TimeSpan Available
        {
            get
            {
                TimeSpan remaining = Deadline - Preparation.Elapsed;
                return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
            }
        }
    }

    internal static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<IReadOnlyList<LabelBox>> obstacles, TimeSpan searchBudget)
    {
        var batch = new Batch(labels, obstacles, searchBudget);
        if (labels.Count == 0)
        {
            return new LabelLayoutResult(batch.Placements, 0, []);
        }

        LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Information, nameof(LabelBatchLayout), "Layout: " + labels.Count + " labels", null);
        if (!Classify(batch) || !Place(batch))
        {
            batch.Status = LabelSolveStatus.TimeLimit;
        }

        return Finish(batch);
    }

    private static bool Classify(Batch batch)
    {
        for (var i = 0; i < batch.Labels.Count; i++)
        {
            LabelCandidate staff = LabelCandidates.Default(batch.Labels[i]);
            batch.Defaults[i] = staff;
            batch.Created[i] = new Dictionary<string, LabelCandidate> { { staff.CandidateKey, staff } };
            batch.ObstacleRejected[i] = [];
        }

        LabelRole[] roles = LabelClassifier.Classify(batch.Labels);
        if (!BuildObstacleIndexes(batch))
        {
            return false;
        }

        bool[] pinned = LabelClassifier.PinFreeLongs(batch.Labels, roles, batch.Defaults,
            (i, candidate) => IsObstacleClear(batch, i, candidate),
            () => batch.Available <= TimeSpan.Zero || batch.Checks > LabelLayoutConfig.MaxPreparationChecks);
        for (var i = 0; i < batch.Labels.Count; i++)
        {
            batch.Roles[i] = roles[i];
            batch.Pinned[i] = pinned[i];
        }

        return batch.Available > TimeSpan.Zero && batch.Checks <= LabelLayoutConfig.MaxPreparationChecks;
    }

    private static bool BuildObstacleIndexes(Batch batch)
    {
        for (int i = 0; i < batch.Labels.Count; i++)
        {
            if (batch.Available <= TimeSpan.Zero)
            {
                return false;
            }

            var boxes = batch.Obstacles[i];
            if (batch.Indexes.ContainsKey(boxes))
            {
                continue;
            }

            var index = new PlanXyIndex(LabelLayoutConfig.SpatialCellSize(batch.Labels[i].Height));
            for (int j = 0; j < boxes.Count; j++)
            {
                if (batch.Available <= TimeSpan.Zero)
                {
                    return false;
                }

                index.Add(j, boxes[j].ToXy());
            }

            batch.Indexes.Add(boxes, index);
            batch.OversizedObstacleCount += index.OversizedCount;
        }

        return true;
    }

    private static bool IsObstacleClear(Batch batch, int labelIndex, LabelCandidate candidate)
    {
        bool isDefault = candidate.CandidateKey == batch.Defaults[labelIndex].CandidateKey;
        if (isDefault && batch.DefaultObstacleClear[labelIndex] is { } cached)
        {
            return cached;
        }

        var boxes = batch.Obstacles[labelIndex];
        bool clear = batch.Indexes[boxes].Visit(candidate.Envelope.ToXy(), id =>
        {
            if (!boxes[id].Intersects(candidate.Envelope))
            {
                return true;
            }

            batch.Checks++;
            return batch.Checks <= LabelLayoutConfig.MaxPreparationChecks && batch.Available > TimeSpan.Zero
                && !LabelGeometry.IntersectsObstacle(candidate, boxes[id]);
        });
        // Только штатный кандидат проверяется и при закреплении, и при размещении.
        if (isDefault && batch.Available > TimeSpan.Zero && batch.Checks <= LabelLayoutConfig.MaxPreparationChecks)
        {
            batch.DefaultObstacleClear[labelIndex] = clear;
        }

        return clear;
    }

    private static bool Place(Batch batch)
    {
        var order = new int[batch.Labels.Count];
        for (int i = 0; i < order.Length; i++)
        {
            order[i] = i;
        }

        Array.Sort(order, (left, right) =>
        {
            int pinned = batch.Pinned[right].CompareTo(batch.Pinned[left]);
            if (pinned != 0)
            {
                return pinned;
            }

            int chain = batch.Labels[left].ChainId.CompareTo(batch.Labels[right].ChainId);
            if (chain != 0)
            {
                return chain;
            }

            int sequence = batch.Labels[left].Sequence.CompareTo(batch.Labels[right].Sequence);
            return sequence != 0 ? sequence : left.CompareTo(right);
        });

        var placed = new PlanXyIndex(LabelLayoutConfig.SpatialCellSize(batch.Labels[0].Height));
        var chains = new Dictionary<int, List<LabelCandidate>>();
        for (int n = 0; n < order.Length; n++)
        {
            if (batch.Available <= TimeSpan.Zero)
            {
                return false;
            }

            int i = order[n];
            int chainId = batch.Labels[i].ChainId;
            if (!chains.TryGetValue(chainId, out var chain))
            {
                chains.Add(chainId, chain = []);
            }

            if (!PlaceLabel(batch, i, chain, placed))
            {
                return false;
            }

            if (batch.Placements[i] is { } chosen)
            {
                chain.Add(chosen);
                placed.Add(i, chosen.Envelope.ToXy());
            }
        }

        return true;
    }

    private static bool PlaceLabel(Batch batch, int i, List<LabelCandidate> chain, PlanXyIndex placed)
    {
        var rejected = new List<LabelBox>(8);
        batch.ObstacleRejected[i] = rejected;
        int validCount = 0;
        var candidates = LabelCandidates.Enumerate(batch.Labels[i], batch.Roles[i], batch.Pinned[i], LabelSearchRange.All, batch.Created[i]);
        foreach (var candidate in candidates)
        {
            if (batch.Available <= TimeSpan.Zero)
            {
                return false;
            }

            bool clear = IsObstacleClear(batch, i, candidate);
            if (batch.Checks > LabelLayoutConfig.MaxPreparationChecks || batch.Available <= TimeSpan.Zero)
            {
                return false;
            }

            if (clear)
            {
                validCount++;
                bool free = IsPlacementClear(batch, candidate, chain, placed);
                if (batch.Available <= TimeSpan.Zero)
                {
                    return false;
                }

                if (free)
                {
                    batch.Placements[i] = candidate;
                    return true;
                }
            }
            else if (rejected.Count < 8)
            {
                rejected.Add(candidate.Box);
            }
#if DEBUG
            batch.DebugRejectedBoxes.Add(candidate.Box);
#endif

            // Лимит относится к свободным от статики кандидатам, как в прежнем Top-K.
            if (validCount == LabelSearchRange.All.CandidateCap)
            {
                break;
            }
        }

        return true;
    }

    private static bool IsPlacementClear(Batch batch, LabelCandidate candidate, IReadOnlyList<LabelCandidate> chain, PlanXyIndex placed)
    {
        if (!RespectsChainOrder(batch, candidate, chain))
        {
            return false;
        }

        LabelBox reach = candidate.Envelope.Expand(LabelLayoutConfig.GeometryToleranceFt);
        return placed.Visit(reach.ToXy(), id =>
        {
            if (!batch.Placements[id]!.Envelope.Intersects(reach))
            {
                return true;
            }

            batch.PlacedConflictChecks++;
            return batch.Available > TimeSpan.Zero && !LabelGeometry.Conflicts(candidate, batch.Placements[id]!);
        });
    }

    private static bool RespectsChainOrder(Batch batch, LabelCandidate candidate, IReadOnlyList<LabelCandidate> chain)
    {
        for (int i = 0; i < chain.Count; i++)
        {
            if (batch.Available <= TimeSpan.Zero || LabelGeometry.ViolatesChainOrder(candidate, chain[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static LabelLayoutResult Finish(Batch batch)
    {
        var placedKeys = new List<string>();
        var placedChosen = new List<LabelCandidate?>();
        var unresolvedKeys = new List<string>();
        var unresolvedChosen = new List<LabelCandidate?>();
        var rejected = new List<LabelBox>();
        int unresolved = 0;
        for (int i = 0; i < batch.Placements.Length; i++)
        {
            string key = batch.Defaults[i].TextKey;
            if (batch.Placements[i] is { } candidate)
            {
                placedKeys.Add(key);
                placedChosen.Add(candidate);
                continue;
            }

            unresolved++;
            unresolvedKeys.Add(key);
            unresolvedChosen.Add(null);
            rejected.AddRange(batch.ObstacleRejected[i] ?? []);
        }

        var components = new List<LabelComponentPlan>(2);
        if (placedKeys.Count > 0)
        {
            components.Add(new LabelComponentPlan(string.Join("|", placedKeys), placedKeys, placedChosen, LabelSolveStatus.Feasible));
        }

        if (unresolvedKeys.Count > 0)
        {
            LabelSolveStatus status = batch.Status == LabelSolveStatus.TimeLimit ? LabelSolveStatus.TimeLimit : LabelSolveStatus.Unresolved;
            LabelRejectReason reason = status == LabelSolveStatus.TimeLimit
                ? LabelRejectReason.TimeLimit
                : rejected.Count > 0 ? LabelRejectReason.ObstacleBlocked : LabelRejectReason.NoCandidate;
            components.Add(new LabelComponentPlan(string.Join("|", unresolvedKeys), unresolvedKeys, unresolvedChosen, status, reason, rejected));
        }

        int candidateCount = 0;
        for (int i = 0; i < batch.Created.Length; i++)
        {
            candidateCount += batch.Created[i]?.Count ?? 0;
        }

        return new LabelLayoutResult(batch.Placements, unresolved, components, batch.Checks, candidateCount, batch.PlacedConflictChecks, batch.OversizedObstacleCount)
        {
#if DEBUG
            DebugRejectedBoxes = batch.DebugRejectedBoxes,
#endif
        };
    }
}
