using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Final collinear merge: the last merge of line placement (13). Joins surviving collinear lines on the axis of the winner.
internal static class FinalCollinearMerge
{
    internal static DimLine? BuildLine(DimLine left, DimLine right, RoomLineCornerJoin.AxisSpan axis, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        MergeFrame pair = MergeFrame.Create(left, right);
        if (!pair.HaveSameShiftWithinGap(DimensionThresholds.MergeMaxPerpMm)
            || !pair.AreAlongRangesConnected(UnitManager.MmToFoot(300))
            || PlanWallAxes.CalculateWallSeparationScore(pair.Frame.Span, pair.ItemSpan, walls) < 1)
        {
            return null;
        }

        return RoomMergePair.WithPerimeterWallAxes(RoomMergePair.BuildMergedLine(pair, axis), walls);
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
                    MergeFrame frame = MergeFrame.Create(lines[i], lines[j]);
                    if (!frame.HaveSameShiftWithinGap(DimensionThresholds.MergeMaxPerpMm) || !frame.AreAlongRangesConnected(UnitManager.MmToFoot(300)))
                    {
                        continue;
                    }

                    // The merged line takes the axis of the winner (the longer line); no 250 mm step rule.
                    RoomLineCornerJoin.AxisSpan span = frame.CreateSpanAtOffset(frame.Frame.PerpOffset);
                    if (BuildLine(lines[i], lines[j], span, context.Scoring.GapWalls) is not DimLine joined)
                    {
                        continue;
                    }

                    if (RoomMergePair.GetAxisRejectionReason(frame, span, context.Scoring.GapWalls, context.Scoring.Own) is not null)
                    {
                        Reject("own or nearby wall on the winner axis");
                        continue;
                    }

                    DimLine[] neighbours = [.. lines.Where((_, k) => k != i && k != j)];
                    if (!PlanWallAxes.HasMovementClearance(lines[i], joined, clearance, neighbours)
                        || !PlanWallAxes.HasMovementClearance(lines[j], joined, clearance, neighbours))
                    {
                        Reject("clearance below max(1000 mm, shift)");
                        continue;
                    }

                    PreparedDimensionReferences references = context.MergeReferences(lines[i], lines[j]);
                    ChainFact[] parents = [CreateFact(lines[i]), CreateFact(lines[j])];
                    (DimLine? scored, _, string? joinMiss) = RetainedMerge.Evaluate(context, joined, references, parents, neighbours);
                    if (scored is null)
                    {
                        Reject(joinMiss!);
                        continue;
                    }

                    int leftId = lines[i].TraceId;
                    int rightId = lines[j].TraceId;
                    RetainedMerge.Commit(context, lines, i, j, scored with { ReferenceKeys = [.. references.Faces.Select(static face => face.StableKey)] },
                        DimLineStyles.Planning, source => $"#{leftId}+#{rightId}->#{source.TraceId} final collinear");
                    accepted++;
                    changed = true;
                }
            }
        } while (changed);

        DimLineJournal.LogStageMessage(DimLineStyles.Planning, $"Final collinear: accepted {accepted}; skipped {string.Join(", ", rejected.Select(static pair => pair.Key + " " + pair.Value))}");
        return RunLines.FromLines(lines);

        void Reject(string reason) => rejected[reason] = rejected.TryGetValue(reason, out int count) ? count + 1 : 1;

        ChainFact CreateFact(DimLine source)
            => DimensionChainRequests.CreateRetainedChainFact(context, source, context.ReferencesOf(source))!;
    }
}
