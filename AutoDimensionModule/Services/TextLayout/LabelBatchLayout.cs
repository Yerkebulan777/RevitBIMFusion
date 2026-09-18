using AutoDimensionModule.Services;

namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelBatchLayout
{
    private sealed class Batch(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<IReadOnlyList<LabelBox>> obstacles)
    {
        internal readonly IReadOnlyList<LayoutLabel> Labels = labels;
        internal readonly IReadOnlyList<IReadOnlyList<LabelBox>> Obstacles = obstacles;
        internal readonly LabelCandidate[] Defaults = new LabelCandidate[labels.Count];
        internal readonly LabelCandidate? [] Placements = new LabelCandidate? [labels.Count];
        internal LabelRole[] Roles = [];
        internal readonly IReadOnlyList<LabelBox>[] ObstacleRejected = new IReadOnlyList<LabelBox>[labels.Count];
        internal readonly Dictionary<IReadOnlyList<LabelBox>, PlanXyIndex> Indexes = [];
        internal readonly Dictionary<string, LabelCandidate>[] Created = new Dictionary<string, LabelCandidate>[labels.Count];
        internal long Checks;
        internal long PlacedConflictChecks;
        internal int OversizedObstacleCount;
    }

    internal static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<IReadOnlyList<LabelBox>> obstacles)
    {
        var batch = new Batch(labels, obstacles);
        if (labels.Count == 0)
        {
            return new LabelLayoutResult(batch.Placements, 0, []);
        }

        Classify(batch);
        Place(batch);
        return Finish(batch);
    }

    private static void Classify(Batch batch)
    {
        for (var i = 0; i < batch.Labels.Count; i++)
        {
            LabelCandidate staff = LabelCandidates.Default(batch.Labels[i]);
            batch.Defaults[i] = staff;
            batch.Created[i] = new Dictionary<string, LabelCandidate> { { staff.CandidateKey, staff } };
            batch.ObstacleRejected[i] = [];
        }

        batch.Roles = LabelClassifier.Classify(batch.Labels);
        BuildObstacleIndexes(batch);
    }

    private static void BuildObstacleIndexes(Batch batch)
    {
        for (int i = 0; i < batch.Labels.Count; i++)
        {
            var boxes = batch.Obstacles[i];
            if (batch.Indexes.ContainsKey(boxes))
            {
                continue;
            }

            var index = new PlanXyIndex(LabelLayoutConfig.SpatialCellSize(batch.Labels[i].Height));
            for (int j = 0; j < boxes.Count; j++)
            {
                index.Add(j, boxes[j].ToXy());
            }

            batch.Indexes.Add(boxes, index);
            batch.OversizedObstacleCount += index.OversizedCount;
        }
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

    private static void Place(Batch batch)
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
            int i = order[n];
            PlaceLabel(batch, i, placed);
            if (batch.Placements[i] is { } chosen)
            {
                placed.Add(i, chosen.Envelope.ToXy());
            }
        }
    }

    private static void PlaceLabel(Batch batch, int i, PlanXyIndex placed)
    {
        if (LabelClassifier.IsFit(batch.Labels[i]))
        {
            batch.Placements[i] = batch.Defaults[i];
            return;
        }

        var rejected = new List<LabelBox>(8);
        batch.ObstacleRejected[i] = rejected;
        foreach (var candidate in LabelCandidates.Enumerate(batch.Labels[i], batch.Roles[i], LabelSearchRange.All, batch.Created[i])
            .Take(LabelSearchRange.All.CandidateCap))
        {
            if (IsObstacleClear(batch, i, candidate))
            {
                if (IsPlacementClear(batch, candidate, placed))
                {
                    batch.Placements[i] = candidate;
                    return;
                }
            }
            else if (rejected.Count < 8)
            {
                rejected.Add(candidate.Box);
            }
        }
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
            return !LabelGeometry.Conflicts(candidate, batch.Placements[id]!);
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
            LabelRejectReason reason = rejected.Count > 0 ? LabelRejectReason.ObstacleBlocked : LabelRejectReason.NoCandidate;
            components.Add(new LabelComponentPlan(string.Join("|", unresolvedKeys), unresolvedKeys, unresolvedChosen, LabelSolveStatus.Unresolved, reason, rejected));
        }

        int candidateCount = 0;
        for (int i = 0; i < batch.Created.Length; i++)
        {
            candidateCount += batch.Created[i]?.Count ?? 0;
        }

        return new LabelLayoutResult(batch.Placements, unresolved, components, batch.Checks, candidateCount, batch.PlacedConflictChecks, batch.OversizedObstacleCount);
    }
}
