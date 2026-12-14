using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Core;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class DimensionReferenceSelection
{
    internal readonly record struct Result(IReadOnlyList<long> Ids, List<int> Faces);

    internal readonly record struct Face(string Key, long RawId, DimensionFacePick Pick, bool CrossesLine)
    {
        internal double AlongMm { get; init; } = Pick.Along;
        internal XYZ Center { get; init; } = XYZ.Zero;
        internal WitnessHost Host { get; init; } = WitnessHost.Other;
    }

    internal sealed record Input(DimLine Line, IReadOnlyList<long> BoundIds, Face[] Faces)
    {
        internal IReadOnlyDictionary<long, string>? Miss { get; init; }
    }

    internal sealed record Decision(Result Original, Result Selected, string[] CrossingFaces, string[] ExcludedFaces, string?[] Dropped)
    {
        internal string[] CornerFaces { get; init; } = [];
    }

    internal sealed record LineDecision(DimLine Line, Decision References, DuplicateLineFilter.Removal? Removal, Dictionary<long, string> Miss)
    {
        internal IReadOnlyList<(int SourceLine, int FaceIndex)> TransferredFaces { get; init; } = [];

        internal bool AdoptedFromDuplicate { get; init; }
    }

    internal sealed record Batch(LineDecision[] Lines, List<DimLine> Rooms, List<DimLine> Perimeter);

    internal static Batch SelectLinesAndReferences(
        IReadOnlyList<Input> inputs,
        int roomCount,
        bool filterEnabled,
        bool selectDuplicates = true,
        ILookup<long, PlanWallAxes.Axis>? wallAxes = null)
    {
        LineDecision[] lines = EvaluateLineCandidates(inputs, selectDuplicates, wallAxes, roomCount);
        if (filterEnabled)
        {
            GiveLoserFacesToWinners(inputs, lines, wallAxes);
        }

        var rooms = new List<DimLine>();
        var perimeter = new List<DimLine>();
        for (int i = 0; i < lines.Length; i++)
        {
            string[] keys =
            [
                .. lines[i].References.Selected.Faces.Select(index => inputs[i].Faces[index].Key),
                .. lines[i].TransferredFaces.Select(pair => inputs[pair.SourceLine].Faces[pair.FaceIndex].Key),
            ];
            lines[i] = lines[i] with { Line = lines[i].Line with { ReferenceKeys = keys, ReferenceMiss = lines[i].Miss } };
            if (!filterEnabled || lines[i].Removal is null)
            {
                (i < roomCount ? rooms : perimeter).Add(lines[i].Line);
            }
        }

        return new Batch(lines, rooms, perimeter);
    }

    private sealed record TransferState(
        IReadOnlyList<Input> Inputs,
        LineDecision[] Lines,
        List<(int SourceLine, int FaceIndex)>[] ActiveFaces,
        List<(int SourceLine, int FaceIndex)>[] Transferred,
        bool[] AdoptedFromDuplicate,
        ILookup<long, PlanWallAxes.Axis>? WallAxes)
    {
        internal Face FaceOf((int SourceLine, int FaceIndex) item) => Inputs[item.SourceLine].Faces[item.FaceIndex];

        internal double PositionOf((int SourceLine, int FaceIndex) item, XYZ axis)
            => Inputs[item.SourceLine].Line.ProjectFacePositionMm(FaceOf(item).AlongMm, axis);
    }

    // Transfers all non-duplicate faces (including longitudinal walls) and element IDs/votes from removed duplicates to winners.
    // A taken face beyond the winner's span (ends differ by up to 500 mm) would be lost, so the winner is stretched to cover it.
    private static void GiveLoserFacesToWinners(
        IReadOnlyList<Input> inputs, LineDecision[] lines, ILookup<long, PlanWallAxes.Axis>? wallAxes)
    {
        var state = new TransferState(
            inputs,
            lines,
            [.. lines.Select((decision, i) => decision.References.Selected.Faces.Select(index => (i, index)).ToList())],
            [.. Enumerable.Range(0, lines.Length).Select(static _ => new List<(int, int)>())],
            new bool[lines.Length],
            wallAxes);

        // Single-winner removals (SameFaces and Similar) first, so multi-supporter removals see already-adopted faces and IDs.
        for (int loser = 0; loser < lines.Length; loser++)
        {
            if (lines[loser].Removal is { CoveringLines: [int winner] })
            {
                TransferToWinner(loser, winner, state);
            }
        }

        for (int loser = 0; loser < lines.Length; loser++)
        {
            if (lines[loser].Removal is { CoveringLines.Length: > 1 } removal)
            {
                DistributeToSupporters(loser, ResolveSurvivingSupporters(removal.CoveringLines, lines), state);
            }
        }

        for (int i = 0; i < lines.Length; i++)
        {
            if (state.Transferred[i].Count > 0 || state.AdoptedFromDuplicate[i])
            {
                lines[i] = lines[i] with
                {
                    TransferredFaces = [.. state.Transferred[i]],
                    AdoptedFromDuplicate = state.AdoptedFromDuplicate[i],
                };
            }
        }
    }

    private static int[] ResolveSurvivingSupporters(int[] coveringLines, LineDecision[] lines)
    {
        var resolved = new List<int>();
        var visited = new HashSet<int>();
        var stack = new Stack<int>(coveringLines);
        while (stack.Count > 0)
        {
            int current = stack.Pop();
            if (!visited.Add(current))
            {
                continue;
            }

            if (lines[current].Removal is { CoveringLines.Length: > 0 } removal)
            {
                foreach (int parent in removal.CoveringLines)
                {
                    stack.Push(parent);
                }
            }
            else
            {
                resolved.Add(current);
            }
        }

        resolved.Sort();
        return [.. resolved];
    }

    private static void TransferToWinner(int loser, int winner, TransferState state)
    {
        LineDecision[] lines = state.Lines;
        HashSet<string> held = [.. state.ActiveFaces[winner].Select(item => state.FaceOf(item).Key)];
        DimLine winningLine = lines[winner].Line;
        XYZ axis = winningLine.Direction;
        double[] heldMm = [.. state.ActiveFaces[winner].Select(item => state.PositionOf(item, axis))];
        (int SourceLine, int FaceIndex)[] candidates = [.. state.ActiveFaces[loser].Where(item => !held.Contains(state.FaceOf(item).Key))];
        (int SourceLine, int FaceIndex)[] taken =
        [
            .. candidates.Where(item =>
            {
                Face face = state.FaceOf(item);
                if (face.Host != WitnessHost.Grid && PlanWallAxes.IsFarAuxiliaryHost(state.WallAxes, face.RawId, winningLine))
                {
                    return false;
                }

                double position = state.PositionOf(item, axis);
                return !heldMm.Any(mm => FaceDuplicateRule.IsGeometric(mm - position));
            }),
        ];

        // Wall ids without a face of their own must also stay within OwnWallMaxMm of the winner; ids of active faces follow the faces.
        long[] donorIds =
        [
            .. KeepNearHosts(lines[loser].Line.BoundaryRawIds, winningLine, lines[loser].Line, state)
                .Concat(state.ActiveFaces[loser].Select(item => state.FaceOf(item).RawId)
                    .Where(id => !PlanWallAxes.IsFarAuxiliaryHost(state.WallAxes, id, winningLine))),
        ];
        DimLine updated = AdoptDuplicateIds(
            winningLine,
            lines[loser].Line,
            donorIds.Distinct(),
            taken.Any(item => state.FaceOf(item).Host == WitnessHost.Along));

        if (state.Inputs[winner].Line.Length < state.Inputs[loser].Line.Length)
        {
            updated = updated.ExtendToCover(lines[loser].Line);
        }

        if (taken.Length > 0)
        {
            state.ActiveFaces[winner].AddRange(taken);
            state.Transferred[winner].AddRange(taken);
            updated = StretchToCover(updated, taken.Select(item => state.PositionOf(item, axis)));
            foreach ((int sourceLine, int faceIndex) in taken)
            {
                _ = lines[winner].Miss.Remove(state.Inputs[sourceLine].Faces[faceIndex].RawId);
            }
        }

        if (taken.Length > 0 || !ReferenceEquals(updated, lines[winner].Line))
        {
            state.AdoptedFromDuplicate[winner] = true;
            lines[winner] = lines[winner] with { Line = updated };
        }
    }

    private static void DistributeToSupporters(int loser, int[] supporters, TransferState state)
    {
        if (supporters.Length == 0)
        {
            return;
        }

        LineDecision[] lines = state.Lines;
        var bySupporter = supporters.ToDictionary(static id => id, static _ => new List<long>());
        var assignedIds = new HashSet<long>();
        foreach ((int SourceLine, int FaceIndex) item in state.ActiveFaces[loser])
        {
            Face face = state.FaceOf(item);
            if (FindMatchingSupporter(loser, item, supporters, state) is int supporter)
            {
                bySupporter[supporter].Add(face.RawId);
                _ = assignedIds.Add(face.RawId);
            }
        }

        int fallbackSupporter = FindNearestSupporter(loser, supporters, lines);
        foreach (long rawId in KeepNearHosts(lines[loser].Line.BoundaryRawIds, lines[fallbackSupporter].Line, lines[loser].Line, state))
        {
            if (!assignedIds.Contains(rawId))
            {
                bySupporter[fallbackSupporter].Add(rawId);
            }
        }

        foreach (int supporter in supporters)
        {
            List<long> ids = bySupporter[supporter];
            if (ids.Count == 0)
            {
                continue;
            }

            DimLine updated = AdoptDuplicateIds(lines[supporter].Line, lines[loser].Line, ids.Distinct(), clearPerpendicularOnly: false);
            if (!ReferenceEquals(updated, lines[supporter].Line))
            {
                state.AdoptedFromDuplicate[supporter] = true;
                lines[supporter] = lines[supporter] with { Line = updated };
            }
        }
    }

    private static IEnumerable<long> KeepNearHosts(IEnumerable<long> ids, DimLine receiver, DimLine donor, TransferState state)
    {
        foreach (long id in ids)
        {
            if (!PlanWallAxes.IsFarHandedHost(state.WallAxes, id, receiver))
            {
                yield return id;
            }
            else
            {
                DimLineJournal.LogStageMessage(DimLineStyles.References,
                    "#" + donor.TraceId + ">#" + receiver.TraceId + " hand-off skip far wall " + id + " >" + DimLineLogText.FormatMillimeters(DimensionThresholds.OwnWallMaxMm));
            }
        }
    }

    private static int? FindMatchingSupporter(int loser, (int SourceLine, int FaceIndex) item, int[] supporters, TransferState state)
    {
        Face face = state.FaceOf(item);
        XYZ axis = state.Lines[loser].Line.Direction;
        double loserPosMm = state.PositionOf(item, axis);
        int? best = null;
        double bestDelta = double.MaxValue;
        bool bestSameHost = false;
        foreach (int supporter in supporters)
        {
            foreach (var supportedFace in state.ActiveFaces[supporter])
            {
                Face candidate = state.FaceOf(supportedFace);
                double delta = Math.Abs(loserPosMm - state.PositionOf(supportedFace, axis));
                bool sameHost = FaceDuplicateRule.IsSameHost(face.RawId, candidate.RawId, delta);
                bool geometric = FaceDuplicateRule.IsGeometric(delta);
                if (!sameHost && !geometric)
                {
                    continue;
                }

                if (best is null || (sameHost && !bestSameHost) || (sameHost == bestSameHost && delta < bestDelta))
                {
                    best = supporter;
                    bestDelta = delta;
                    bestSameHost = sameHost;
                }
            }
        }

        return best;
    }

    private static int FindNearestSupporter(int loser, int[] supporters, LineDecision[] lines)
    {
        DimLine loserLine = lines[loser].Line;
        int best = supporters[0];
        double bestPerp = double.MaxValue;
        foreach (int supporter in supporters)
        {
            (_, _, double perp) = lines[supporter].Line.ProjectInto(loserLine);
            double gap = Math.Abs(perp - loserLine.PerpOffset);
            if (gap < bestPerp)
            {
                bestPerp = gap;
                best = supporter;
            }
        }

        return best;
    }

    private static DimLine AdoptDuplicateIds(DimLine winner, DimLine loser, IEnumerable<long> donorIds, bool clearPerpendicularOnly)
    {
        DimLine adopted = winner.WithAdoptedVotes(donorIds, loser, "dup");
        if ((clearPerpendicularOnly || !loser.PerpendicularOnly) && adopted.PerpendicularOnly)
        {
            adopted = adopted with { PerpendicularOnly = false };
        }

        if (adopted.ElementWeights.Count == 0
            || BoundaryWeightExtensions.ElectLineWeight(adopted.ElementWeights, adopted.HostId) is not { } elected)
        {
            return adopted;
        }

        return elected.Weight == adopted.Weight && elected.HostId == adopted.HostId && elected.Why == adopted.WeightWhy
            ? adopted
            : adopted with { Weight = elected.Weight, HostId = elected.HostId, WeightWhy = elected.Why };
    }

    // Positions are absolute along the line's axis. A face inside the span needs no stretch; the margin makes the segment cross the face plane.
    private static DimLine StretchToCover(DimLine line, IEnumerable<double> alongMm)
    {
        double margin = UnitManager.MmToFoot(DimensionThresholds.FaceMatchMm);
        foreach (double mm in alongMm)
        {
            double along = UnitManager.MmToFoot(mm);
            if (along < line.AlongMin)
            {
                line = line with { AlongMin = along - margin };
            }
            else if (along > line.AlongMax)
            {
                line = line with { AlongMax = along + margin };
            }
        }

        return line;
    }

    // Grid is not a shared face here; one entry per key keeps keys and positions parallel.
    private static Face[] DistinctFaces(Input input, IEnumerable<int> indices)
        => [.. indices.Select(index => input.Faces[index]).Where(static face => !face.Pick.IsGrid).GroupBy(static face => face.Key).Select(static group => group.First())];

    /// <param name="selectDuplicates">False skips the removal decision (references and diagnostics are still computed).</param>
    internal static LineDecision[] EvaluateLineCandidates(
        IReadOnlyList<Input> inputs,
        bool selectDuplicates = true,
        ILookup<long, PlanWallAxes.Axis>? wallAxes = null,
        int? roomCount = null)
    {
        Decision[] references = PrepareReferenceDecisions(inputs);
        int activeCount = selectDuplicates ? Math.Max(0, Math.Min(roomCount ?? inputs.Count, inputs.Count)) : inputs.Count;
        var candidates = new DuplicateLineFilter.Candidate[activeCount];
        var scores = new DimLineScore[inputs.Count];
        bool originalDiffers = !selectDuplicates || references.Take(activeCount).Any(static reference =>
            !reference.Original.Faces.SequenceEqual(reference.Selected.Faces)
            || !reference.Original.Ids.SequenceEqual(reference.Selected.Ids));
        DuplicateLineFilter.Candidate[] originalCandidates = originalDiffers
            ? new DuplicateLineFilter.Candidate[activeCount] : [];
        for (int i = 0; i < inputs.Count; i++)
        {
            Input input = inputs[i];
            Decision reference = references[i];
            double[] alongMm = [.. reference.Selected.Faces.Select(index => input.Faces[index].AlongMm)];
            DimensionReferenceDensity.Profile density = DimensionReferenceDensity.MeasureSpacing(alongMm);
            scores[i] = input.Line.Score!.Value with { DensityStepMm = density.StepMm, CrowdedCount = density.CrowdedCount };
            if (i >= activeCount)
            {
                continue;
            }

            Face[] picked = DistinctFaces(input, reference.Selected.Faces);
            string[] faces = [.. picked.Select(static face => face.Key)];
            candidates[i] = new DuplicateLineFilter.Candidate([.. reference.Selected.Ids], faces, scores[i].Total, input.Line.TraceId, input.Line)
            {
                FaceAlongMm = [.. picked.Select(static face => face.AlongMm)],
                FaceCenters = [.. picked.Select(static face => face.Center)],
                FaceHostIds = [.. picked.Select(static face => face.RawId)],
                WallAxes = wallAxes,
                CrossingFaces = reference.CrossingFaces,
                CornerFaces = reference.CornerFaces,
            };
            if (originalDiffers)
            {
                Face[] original = DistinctFaces(input, reference.Original.Faces);
                originalCandidates[i] = new DuplicateLineFilter.Candidate([.. reference.Original.Ids], [.. original.Select(static face => face.Key)], scores[i].Total, input.Line.TraceId, input.Line)
                {
                    FaceAlongMm = [.. original.Select(static face => face.AlongMm)],
                    FaceHostIds = [.. original.Select(static face => face.RawId)],
                };
            }
        }

        DuplicateLineFilter.CandidateDecision[]? decisions = selectDuplicates ? DuplicateLineFilter.SelectSurvivingLines(candidates, wallAxes) : null;
        var diagnostics = originalDiffers ? DuplicateLineFilter.CountGeometricDuplicates(originalCandidates) : default;
        var result = new LineDecision[inputs.Count];
        for (int i = 0; i < inputs.Count; i++)
        {
            Input input = inputs[i];
            Decision reference = references[i];
            Dictionary<long, string> miss = input.Miss is null ? [] : input.Miss
                .Where(pair => reference.Selected.Ids.Contains(pair.Key)).ToDictionary(static pair => pair.Key, static pair => pair.Value);
            UpdateMissing(input.Faces, reference.Selected.Faces, reference.Dropped, miss, static face => face.RawId);
            AnnotatePartialMisses(input.Faces, reference, miss);

            int duplicateCount = 0;
            int[] partners = [];
            if (i < activeCount)
            {
                (duplicateCount, partners) = originalDiffers
                    ? (diagnostics.Counts![i], diagnostics.Partners![i])
                    : (decisions![i].DuplicateCount, decisions[i].Partners);
            }

            DimLine marked = input.Line with
            {
                Score = scores[i],
                DuplicateFaces = duplicateCount,
                DuplicateWith = [.. partners.Select(index => inputs[index].Line.TraceId).OrderBy(static id => id)],
                CrossingFaceReferences = references[i].CrossingFaces,
                CornerFaceReferences = references[i].CornerFaces,
            };
            result[i] = new LineDecision(marked, reference, i < activeCount ? decisions?[i].Removal : null, miss);
        }

        return result;
    }

    internal const string PartialMissPrefix = "face-";

    internal const char DetailSeparator = '@';

    /// <summary>The bare reason code of a miss text, without the rendered detail.</summary>
    internal static string WithoutDetail(string reason)
    {
        int at = reason.IndexOf(DetailSeparator);
        return at < 0 ? reason : reason[..at];
    }

    // Turns "face-near" of a kept host (or "near"/"ends" of a wholly lost host) into "face-near@175/t50 vs 5221821+-3 own +-50/t50":
    // position along the line and thickness of the lost face, neighbours of other hosts within FacePickMm
    // (+ kept, - dropped, offset in mm) and the host's own other faces (same marks, offset, thickness).
    // A host with several dropped faces is described by its first one.
    internal static void AnnotatePartialMisses(IReadOnlyList<Face> faces, Decision reference, Dictionary<long, string> miss)
    {
        var done = new HashSet<long>();
        for (int index = 0; index < faces.Count; index++)
        {
            long host = faces[index].RawId;
            // UpdateMissing stores the bare reason for a wholly lost host and "face-<reason>" for a partial loss.
            string? reason = reference.Dropped.Length > index ? reference.Dropped[index] : null;
            if (reason is null
                // Only "near" has neighbours to name; "ends" is about the wall's own end faces.
                || !miss.TryGetValue(host, out string? tag) || !((tag == reason && reason == "near") || tag.StartsWith(PartialMissPrefix, StringComparison.Ordinal))
                || !done.Add(host))
            {
                continue;
            }

            double along = faces[index].Pick.Along;
            string Mark(int k) => (reference.Selected.Faces.Contains(k) ? "+" : "-") + DimensionThresholds.RoundMm(faces[k].Pick.Along - along);
            string near = string.Join(",", reference.Original.Faces
                .Where(k => faces[k].RawId != host && DimensionThresholds.RoundMm(Math.Abs(faces[k].Pick.Along - along)) < DimensionThresholds.FacePickMm)
                .Select(k => faces[k].RawId + Mark(k)));
            string own = string.Join(",", reference.Original.Faces
                .Where(k => k != index && faces[k].RawId == host)
                .Select(k => Mark(k) + "/t" + DimensionThresholds.RoundMm(faces[k].Pick.Thickness)));
            miss[host] = tag + DetailSeparator + DimensionThresholds.RoundMm(along) + "/t" + DimensionThresholds.RoundMm(faces[index].Pick.Thickness)
                + (near.Length == 0 ? " no neighbour" : " vs " + near) + (own.Length == 0 ? string.Empty : " own " + own);
        }
    }

    internal static void UpdateMissing<T>(IReadOnlyList<T> candidates, IReadOnlyList<int> kept, string?[]? dropped, Dictionary<long, string> miss, Func<T, long> rawIdOf)
    {
        var keptHosts = new HashSet<long>();
        foreach (int index in kept)
        {
            long rawId = rawIdOf(candidates[index]);
            _ = keptHosts.Add(rawId);
            _ = miss.Remove(rawId);
        }

        for (int index = 0; index < candidates.Count; index++)
        {
            long rawId = rawIdOf(candidates[index]);
            string? reason = dropped?[index];
            if (keptHosts.Contains(rawId))
            {
                // One face of a kept host was lost: "face-near" etc. so the dimension row shows it.
                if (reason is not null && !miss.ContainsKey(rawId))
                {
                    miss[rawId] = PartialMissPrefix + reason;
                }

                continue;
            }

            if (reason is not null && (!miss.TryGetValue(rawId, out string? previous) || (reason == "ends" && previous != "ends")))
            {
                miss[rawId] = reason;
            }
        }
    }

    internal static Decision[] PrepareReferenceDecisions(IReadOnlyList<Input> inputs)
    {
        var decisions = new Decision[inputs.Count];
        for (int i = 0; i < inputs.Count; i++)
        {
            Input input = inputs[i];
            var reasons = new string?[input.Faces.Length];
            Result selected = new(input.BoundIds, Collect(input.BoundIds));
            decisions[i] = new Decision(selected, selected,
                [.. selected.Faces.Where(index => input.Faces[index].CrossesLine)
                    .Select(index => input.Faces[index].Key).Distinct()], [], reasons)
            {
                CornerFaces = [.. selected.Faces.Select(index => input.Faces[index])
                    .Where(face => IsCornerFace(input.Line, face))
                    .Select(static face => face.Key).Distinct()],
            };

            List<int> Collect(IReadOnlyList<long> ids)
            {
                Array.Clear(reasons, 0, reasons.Length);
                int[] indices = [.. Enumerable.Range(0, input.Faces.Length).Where(index => ids.Contains(input.Faces[index].RawId))];
                var rejected = new string?[indices.Length];
                double minAlong = indices.Length == 0 ? 0 : indices.Min(index => input.Faces[index].Pick.Along);
                double maxAlong = indices.Length == 0 ? 0 : indices.Max(index => input.Faces[index].Pick.Along);
                bool[] protectedFaces = [.. indices.Select(index => input.Faces[index].CrossesLine && input.Faces[index].Host == WitnessHost.Crossing
                    && input.Faces[index].Pick.Along > minAlong && input.Faces[index].Pick.Along < maxAlong)];
                DimensionFacePick[] picks = [.. indices.Select((index, k) => input.Faces[index].Pick with
                {
                    Rank = DimensionFacePick.RankOf(input.Faces[index].Host, IsCornerFace(input.Line, input.Faces[index]), protectedFaces[k]),
                })];
                IReadOnlyList<int> kept = DimensionFacePick.SelectUsableFaces(picks, DimensionThresholds.FacePickMm, rejected, protectedFaces: protectedFaces);
                for (int k = 0; k < indices.Length; k++)
                {
                    reasons[indices[k]] = rejected[k];
                }

                return [.. kept.Select(index => indices[index])];
            }
        }

        return decisions;
    }

    // Грань поперечной стены, пересекающей линию, угловой не считается, даже если Id принят как corner на этапе 05.
    private static bool IsCornerFace(DimLine line, Face face)
        => !(face.CrossesLine && face.Host == WitnessHost.Crossing) && line.Adopted.TryGetValue(face.RawId, out string? why) && why == "corner";
}
