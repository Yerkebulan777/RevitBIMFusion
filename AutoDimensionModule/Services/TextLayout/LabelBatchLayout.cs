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
        internal readonly bool[] Pinned = new bool[labels.Count];
        internal readonly LabelRole[] Roles = new LabelRole[labels.Count];
        internal readonly IReadOnlyList<LabelBox>[] ObstacleRejected = new IReadOnlyList<LabelBox>[labels.Count];
        internal readonly Dictionary<IReadOnlyList<LabelBox>, LabelSpatialIndex> Indexes = [];
        internal readonly Dictionary<string, LabelCandidate>[] Created = new Dictionary<string, LabelCandidate>[labels.Count];
        internal readonly Dictionary<string, bool>[] ObstacleClear = new Dictionary<string, bool>[labels.Count];
        internal readonly Stopwatch Preparation = Stopwatch.StartNew();
        internal readonly TimeSpan Deadline = budget;
        internal long CandidateCount;
        internal long ObstacleChecks;
        internal long CollisionChecks;
        internal long PreparationChecks;
        internal TimeSpan ClassificationTime;
        internal TimeSpan CandidateTime;
        internal TimeSpan PlacementTime;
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
            return new LabelLayoutResult(batch.Placements, 0, [], Diagnostics(batch));
        }

        LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Information, nameof(LabelBatchLayout), "Layout: " + labels.Count + " labels", null);

        var stage = Stopwatch.StartNew();
        Classify(batch);
        stage.Stop();
        batch.ClassificationTime = stage.Elapsed;

        stage.Restart();
        bool candidatesReady = FillCandidates(batch);
        stage.Stop();
        batch.CandidateTime = stage.Elapsed;

        bool placed = false;
        if (candidatesReady)
        {
            stage.Restart();
            placed = Place(batch);
            stage.Stop();
            batch.PlacementTime = stage.Elapsed;
        }

        if (!candidatesReady || !placed)
        {
            batch.Status = LabelSolveStatus.TimeLimit;
        }

        return Finish(batch);
    }

    private static void Classify(Batch batch)
    {
        for (var i = 0; i < batch.Labels.Count; i++)
        {
            LabelCandidate staff = LabelCandidates.Default(batch.Labels[i]);
            batch.Defaults[i] = staff;
            batch.Created[i] = new Dictionary<string, LabelCandidate> { { staff.CandidateKey, staff } };
            batch.ObstacleClear[i] = [];
            batch.ObstacleRejected[i] = [];
        }

        LabelRole[] roles = LabelClassifier.Classify(batch.Labels);
        LabelPinResult pin = LabelClassifier.PinFreeLongs(batch.Labels, roles, batch.Defaults, batch.Obstacles, () => batch.Available <= TimeSpan.Zero);
        batch.ObstacleChecks += pin.ObstacleChecks;
        batch.CollisionChecks += pin.CollisionChecks;
        for (var i = 0; i < batch.Labels.Count; i++)
        {
            batch.Roles[i] = roles[i];
            batch.Pinned[i] = pin.Pinned[i];
        }
    }

    private static bool FillCandidates(Batch batch)
    {
        LabelSearchRange range = LabelSearchRange.All;
        for (var i = 0; i < batch.Labels.Count; i++)
        {
            if (batch.Available <= TimeSpan.Zero)
            {
                return false;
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
            LabelCandidate current = batch.Defaults[i];
            Func<int, bool> visitor = id =>
            {
                batch.PreparationChecks++;
                batch.ObstacleChecks++;
                return batch.PreparationChecks <= LabelLayoutConfig.MaxPreparationChecks && batch.Available > TimeSpan.Zero
                    && !LabelGeometry.IntersectsObstacle(current, fixedBoxes[id]);
            };
            foreach (var candidate in candidates)
            {
                batch.CandidateCount++;
                if (batch.Available <= TimeSpan.Zero)
                {
                    return false;
                }

                current = candidate;
                if (!obstacleClear.TryGetValue(candidate.CandidateKey, out bool clear))
                {
                    clear = index.Visit(candidate.Envelope, visitor);
                    if (batch.PreparationChecks > LabelLayoutConfig.MaxPreparationChecks || batch.Available <= TimeSpan.Zero)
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
                else if (rejectedBoxes.Count < 8)
                {
                    rejectedBoxes.Add(candidate.Box);
                }
            }

            batch.ObstacleRejected[i] = rejectedBoxes;
            batch.Candidates[i] = valid;
        }

        return true;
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

        var placed = new List<LabelCandidate>(batch.Labels.Count);
        for (int n = 0; n < order.Length; n++)
        {
            if (batch.Available <= TimeSpan.Zero)
            {
                return false;
            }

            int i = order[n];
            IReadOnlyList<LabelCandidate> options = batch.Candidates[i] ?? [];
            LabelCandidate? chosen = null;
            for (int c = 0; c < options.Count; c++)
            {
                LabelCandidate candidate = options[c];
                bool blocked = false;
                for (int p = 0; p < placed.Count; p++)
                {
                    batch.CollisionChecks++;
                    if (LabelGeometry.Blocks(candidate, placed[p]))
                    {
                        blocked = true;
                        break;
                    }
                }

                if (!blocked)
                {
                    chosen = candidate;
                    break;
                }
            }

            batch.Placements[i] = chosen;
            if (chosen is not null)
            {
                placed.Add(chosen);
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

        return new LabelLayoutResult(batch.Placements, unresolved, components, Diagnostics(batch));
    }

    private static LabelLayoutDiagnostics Diagnostics(Batch batch) =>
        new(batch.CandidateCount, batch.ObstacleChecks, batch.CollisionChecks, batch.ClassificationTime, batch.CandidateTime, batch.PlacementTime);
}
