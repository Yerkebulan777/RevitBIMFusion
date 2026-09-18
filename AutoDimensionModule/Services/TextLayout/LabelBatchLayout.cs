using System.Diagnostics;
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
        internal LabelRole[] Roles = [];
        internal readonly CrossingWallBind[] CrossingWall = new CrossingWallBind[labels.Count];
        internal readonly IReadOnlyList<LabelBox>[] ObstacleRejected = new IReadOnlyList<LabelBox>[labels.Count];
        internal readonly Dictionary<IReadOnlyList<LabelBox>, PlanXyIndex> Indexes = [];
        internal readonly Dictionary<string, LabelCandidate>[] Created = new Dictionary<string, LabelCandidate>[labels.Count];
        internal readonly Stopwatch Preparation = Stopwatch.StartNew();
        internal readonly TimeSpan Deadline = budget;
        internal long Checks;
        internal long PlacedConflictChecks;
        internal int OversizedObstacleCount;
        internal LabelSolveStatus Status = LabelSolveStatus.Feasible;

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

        if (!Prepare(batch) || !Place(batch))
        {
            batch.Status = LabelSolveStatus.TimeLimit;
        }

        return Finish(batch);
    }

    private static bool Prepare(Batch batch)
    {
        batch.Roles = LabelClassifier.Classify(batch.Labels);
        for (int i = 0; i < batch.Labels.Count; i++)
        {
            LabelCandidate staff = LabelCandidates.Default(batch.Labels[i]);
            batch.Defaults[i] = staff;
            batch.Created[i] = new Dictionary<string, LabelCandidate> { { staff.CandidateKey, staff } };
            batch.ObstacleRejected[i] = [];
            LabelRole role = batch.Roles[i];
            batch.CrossingWall[i] = LabelCrossingWall.Bind(batch.Labels, i, staff.Box, batch.Obstacles[i], ref role);
            batch.Roles[i] = role;
        }

        if (!BuildObstacleIndexes(batch))
        {
            return false;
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
        var boxes = batch.Obstacles[labelIndex];
        return batch.Indexes[boxes].Visit(candidate.Box.ToXy(), id =>
        {
            if (!boxes[id].Intersects(candidate.Box))
            {
                return true;
            }

            batch.Checks++;
            return false;
        });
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
            int fit = LabelClassifier.IsFit(batch.Labels[right]).CompareTo(LabelClassifier.IsFit(batch.Labels[left]));
            if (fit != 0)
            {
                return fit;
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
        for (int n = 0; n < order.Length; n++)
        {
            if (batch.Available <= TimeSpan.Zero)
            {
                return false;
            }

            int i = order[n];
            if (!PlaceLabel(batch, i, placed))
            {
                return false;
            }

            if (batch.Placements[i] is { } chosen)
            {
                placed.Add(i, chosen.Envelope.ToXy());
            }
        }

        return true;
    }

    private static bool PlaceLabel(Batch batch, int i, PlanXyIndex placed)
    {
        if (LabelClassifier.IsFit(batch.Labels[i]))
        {
            batch.Placements[i] = batch.Defaults[i];
            return batch.Available > TimeSpan.Zero;
        }

        var rejected = new List<LabelBox>(8);
        batch.ObstacleRejected[i] = rejected;
        int validCount = 0;
        var candidates = LabelCandidates.Enumerate(batch.Labels[i], batch.Roles[i], LabelSearchRange.All, batch.Created[i]);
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
                if (!batch.CrossingWall[i].Allows(candidate.Position.Dot(batch.Labels[i].Along)))
                {
                    continue;
                }

                validCount++;
                bool free = IsPlacementClear(batch, candidate, placed);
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

            // Лимит относится к свободным от статики кандидатам, как в прежнем Top-K.
            if (validCount == LabelSearchRange.All.CandidateCap)
            {
                break;
            }
        }

        return true;
    }

    private static bool IsPlacementClear(Batch batch, LabelCandidate candidate, PlanXyIndex placed)
    {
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

        return new LabelLayoutResult(batch.Placements, unresolved, components, batch.Checks, candidateCount, batch.PlacedConflictChecks, batch.OversizedObstacleCount);
    }
}
