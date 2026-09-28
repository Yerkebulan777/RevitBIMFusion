using AutoDimensionModule.Services;

namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelBatchLayout
{
    private readonly record struct StackColumn(LabelCandidate Locked, int MaxRow);

    private sealed class Batch(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<IReadOnlyList<LabelQuad>> obstacles)
    {
        internal readonly IReadOnlyList<LayoutLabel> Labels = labels;
        internal readonly IReadOnlyList<IReadOnlyList<LabelQuad>> Obstacles = obstacles;
        internal readonly LabelCandidate[] Defaults = new LabelCandidate[labels.Count];
        internal readonly LabelCandidate? [] Placements = new LabelCandidate? [labels.Count];
        internal LabelRole[] Roles = [];
        internal readonly IReadOnlyList<LabelBox>[] ObstacleRejected = new IReadOnlyList<LabelBox>[labels.Count];
        internal readonly Dictionary<IReadOnlyList<LabelQuad>, PlanXyIndex> Indexes = [];
        internal readonly Dictionary<string, LabelCandidate>[] Created = new Dictionary<string, LabelCandidate>[labels.Count];
        internal readonly Dictionary<int, StackColumn> StackColumns = [];
        internal long Checks;
        internal long PlacedConflictChecks;
        internal int OversizedObstacleCount;
    }

    internal static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<IReadOnlyList<LabelQuad>> obstacles)
    {
        var batch = new Batch(labels, obstacles);
        if (labels.Count == 0)
        {
            return new LabelLayoutResult(batch.Placements, 0, []);
        }

        Classify(batch);
        Place(batch);
        return BuildResult(batch);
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
                index.Add(j, boxes[j].Bounds.ToXy());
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
            if (!boxes[id].Intersects(candidate.Frame))
            {
                return true;
            }

            batch.Checks++;
            return false;
        });
    }

    private static void Place(Batch batch)
    {
        int[] order = [.. Enumerable.Range(0, batch.Labels.Count)];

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

            // Половина группы ставится от своего края: к концу — с конца, к началу — с начала. Край цепочки занимает место
            // вдоль линии, столбик строится от края половины.
            bool leftBack = batch.Roles[left].AlongPreference == AlongDirection.Negative;
            bool rightBack = batch.Roles[right].AlongPreference == AlongDirection.Negative;
            int direction = leftBack.CompareTo(rightBack);
            if (direction != 0)
            {
                return direction;
            }

            int sequence = leftBack
                ? batch.Labels[left].Sequence.CompareTo(batch.Labels[right].Sequence)
                : batch.Labels[right].Sequence.CompareTo(batch.Labels[left].Sequence);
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
                RememberColumn(batch, i, chosen);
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

        // Места идут от помещения наружу (OutOfRoom первым): столбик в помещении → свои в помещении → столбик снаружи →
        // свои снаружи. Без помещения OutOfRoom всегда 0 — столбик, затем свои.
        var rejected = new List<LabelBox>(8);
        batch.ObstacleRejected[i] = rejected;
        if (TryStackOnColumn(batch, i, placed, rejected, outOfRoom: 0))
        {
            return;
        }

        bool columnOutside = false;
        foreach (LabelCandidate candidate in LabelCandidates.Enumerate(
            batch.Labels[i],
            batch.Roles[i],
            batch.Created[i]).Take(LabelLayoutConfig.MaxCandidatesPerLabel))
        {
            if (candidate.OutOfRoom != 0 && !columnOutside)
            {
                columnOutside = true;
                if (TryStackOnColumn(batch, i, placed, rejected, outOfRoom: 1))
                {
                    return;
                }
            }

            if (TryAccept(batch, i, candidate, placed, rejected))
            {
                return;
            }
        }

        if (!columnOutside)
        {
            TryStackOnColumn(batch, i, placed, rejected, outOfRoom: 1);
        }
    }

    private static bool TryStackOnColumn(Batch batch, int i, PlanXyIndex placed, List<LabelBox> rejected, int outOfRoom)
    {
        int group = batch.Roles[i].StackGroupId;
        if (group == 0 || !batch.StackColumns.TryGetValue(group, out StackColumn column))
        {
            return false;
        }

        LayoutLabel label = batch.Labels[i];
        for (int row = column.MaxRow + 1; row <= LabelLayoutConfig.MaxRows; row++)
        {
            LabelCandidate candidate = LabelCandidates.ColumnCandidate(label, column.Locked, row);
            if (candidate.OutOfRoom == outOfRoom && TryAccept(batch, i, candidate, placed, rejected))
            {
                return true;
            }
        }

        return false;
    }

    private static void RememberColumn(Batch batch, int i, LabelCandidate chosen)
    {
        int group = batch.Roles[i].StackGroupId;
        if (group == 0)
        {
            return;
        }

        if (!batch.StackColumns.TryGetValue(group, out StackColumn column))
        {
            batch.StackColumns[group] = new StackColumn(chosen, chosen.Row);
            return;
        }

        if (column.Locked.Side == chosen.Side
            && Math.Abs(column.Locked.AlongShift - chosen.AlongShift) <= LabelLayoutConfig.GeometryToleranceFt)
        {
            batch.StackColumns[group] = column with { MaxRow = Math.Max(column.MaxRow, chosen.Row) };
        }
    }

    private static bool TryAccept(Batch batch, int i, LabelCandidate candidate, PlanXyIndex placed, List<LabelBox> rejected)
    {
        if (IsObstacleClear(batch, i, candidate))
        {
            if (IsPlacementClear(batch, candidate, placed))
            {
                batch.Placements[i] = candidate;
                return true;
            }

            return false;
        }

        if (rejected.Count < 8)
        {
            rejected.Add(candidate.Box);
        }

        return false;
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

    private static LabelLayoutResult BuildResult(Batch batch)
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
            components.Add(new LabelComponentPlan(placedKeys, placedChosen, LabelSolveStatus.Feasible));
        }

        if (unresolvedKeys.Count > 0)
        {
            LabelRejectReason reason = rejected.Count > 0 ? LabelRejectReason.ObstacleBlocked : LabelRejectReason.NoCandidate;
            components.Add(new LabelComponentPlan(unresolvedKeys, unresolvedChosen, LabelSolveStatus.Unresolved, reason, rejected));
        }

        int candidateCount = batch.Created.Sum(static created => created?.Count ?? 0);

        return new LabelLayoutResult(batch.Placements, unresolved, components, batch.Checks, candidateCount, batch.PlacedConflictChecks, batch.OversizedObstacleCount);
    }
}
