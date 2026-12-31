using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Rooms;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Settings;
using AutoDimensionModule.Walls;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Merging;

// Final collinear merge: the last merge of line placement (DimStep.Planning). Joins surviving collinear lines on the axis of the winner.
internal static class FinalCollinearMerge
{
    internal static DimLine? BuildLine(DimLine left, DimLine right, AxisSpan axis, IReadOnlyList<PlanWallAxes.Axis> walls, IReadOnlyDictionary<long, RoomOutline>? roomOutlines = null)
    {
        MergeFrame pair = MergeFrame.Create(left, right);
        if (!pair.HaveSameShiftWithinGap(DimensionThresholds.MergeMaxPerpMm)
            || !pair.AreAlongRangesConnected(UnitManager.MmToFoot(300))
            || PlanWallAxes.CalculateWallSeparationScore(pair.Frame.Span, pair.ItemSpan, walls) < 1)
        {
            return null;
        }

        return RoomMergePair.BuildPlanLine(pair, axis, walls, roomOutlines: roomOutlines);
    }

    internal static RunLines Run(DimensionRunContext context, RunLines input, IReadOnlyList<PlanWallAxes.Axis> clearance)
    {
        List<DimLine> lines = input.PerimeterFirst;
        int accepted = 0;
        var rejected = new SortedDictionary<string, int>(StringComparer.Ordinal);
        bool changed;
        do
        {
            changed = false;
            for (int i = 0; i < lines.Count && !changed; i++)
            {
                for (int j = i + 1; j < lines.Count && !changed; j++)
                {
                    if (Build(lines[i], lines[j]) is not DimLine built)
                    {
                        continue;
                    }

                    DimLine[] neighbours = [.. lines.Where((_, k) => k != i && k != j)];
                    if (Evaluate(lines[i], lines[j], built, neighbours) is not DimLine joined)
                    {
                        continue;
                    }

                    if (!RoomLineMerger.TryCompleteAxis(joined, neighbours, TryJoin, out var steps))
                    {
                        Reject("occupied axis");
                        continue;
                    }

                    Commit(i, j, joined);
                    foreach (var step in steps)
                    {
                        Commit(lines.FindIndex(line => ReferenceEquals(line, step.Other)), lines.Count - 1, step.Joined);
                    }

                    changed = true;
                }
            }
        } while (changed);

        DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"Final collinear: accepted {accepted}; skipped {string.Join(", ", rejected.Select(static pair => pair.Key + " " + pair.Value))}");
        return RunLines.FromLines(lines);

        DimLine? TryJoin(DimLine left, DimLine right, DimLine[] neighbours)
            => Build(left, right) is DimLine built ? Evaluate(left, right, built, neighbours) : null;

        DimLine? Build(DimLine left, DimLine right)
        {
            MergeFrame frame = MergeFrame.Create(left, right);
            // The merged line takes the axis of the winner (the longer line); no 250 mm step rule.
            AxisSpan span = frame.CreateSpanAtOffset(frame.Frame.PerpOffset);
            if (BuildLine(left, right, span, context.Scoring.GapWalls, context.Scoring.RoomOutlines) is not DimLine joined)
            {
                return null;
            }

            if (RoomMergePair.GetAxisRejectionReason(frame, span, context.Scoring.GapWalls, context.Scoring.Own, logSection: DimLineStyles.Planning) is not null)
            {
                Reject("own or nearby wall on the winner axis");
                return null;
            }

            return joined;
        }

        DimLine? Evaluate(DimLine left, DimLine right, DimLine joined, DimLine[] neighbours)
        {
            if (!PlanWallAxes.HasMovementClearance(left, joined, clearance, neighbours)
                || !PlanWallAxes.HasMovementClearance(right, joined, clearance, neighbours))
            {
                Reject("clearance below max(1000 mm, shift)");
                return null;
            }

            PreparedDimensionReferences references = context.MergeReferences(left, right);
            ChainFact[] parents = [CreateFact(left), CreateFact(right)];
            (DimLine? scored, _, string? joinMiss) = RetainedMerge.Evaluate(context, joined, references, parents, neighbours);
            if (scored is null)
            {
                Reject(joinMiss!);
                return null;
            }

            return scored with { ReferenceKeys = [.. references.Faces.Select(static face => face.StableKey)] };
        }

        void Commit(int i, int j, DimLine joined)
        {
            int leftId = lines[i].TraceId;
            int rightId = lines[j].TraceId;
            RetainedMerge.Commit(context, lines, i, j, joined,
                DimLineStyles.Planning, source => $"#{leftId}+#{rightId}->#{source.TraceId} final collinear");
            accepted++;
        }

        void Reject(string reason) => rejected[reason] = rejected.TryGetValue(reason, out int count) ? count + 1 : 1;

        ChainFact CreateFact(DimLine source)
            => DimensionChainRequests.CreateRetainedChainFact(context, source, context.ReferencesOf(source))!;
    }
}
