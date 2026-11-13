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

    internal sealed record LineDecision(DimLine Line, Decision References, DuplicateLineFilter.Removal? Removal, Dictionary<long, string> Miss);
    internal sealed record Batch(LineDecision[] Lines, List<DimLine> Rooms, List<DimLine> Perimeter);

    internal static Batch SelectLinesAndReferences(
        IReadOnlyList<Input> inputs,
        int roomCount,
        bool filterEnabled,
        bool selectDuplicates = true,
        ILookup<long, PlanWallAxes.Axis>? wallAxes = null)
    {
        LineDecision[] lines = EvaluateLineCandidates(inputs, selectDuplicates, wallAxes);
        if (filterEnabled)
        {
            GiveLoserFacesToWinners(inputs, lines);
        }

        var rooms = new List<DimLine>();
        var perimeter = new List<DimLine>();
        for (int i = 0; i < lines.Length; i++)
        {
            if (!filterEnabled || lines[i].Removal is null)
            {
                (i < roomCount ? rooms : perimeter).Add(lines[i].Line);
            }
        }

        return new Batch(lines, rooms, perimeter);
    }

    // Faces are collected again from the line's Ids after plan stages 11–12, so the winner takes the hosts of the faces it lacks.
    // A wall along the line is not taken: it would count as the winner's own wall.
    // A taken face beyond the winner's span (ends differ by up to 500 mm) would be lost, so the winner is stretched to cover it.
    private static void GiveLoserFacesToWinners(IReadOnlyList<Input> inputs, LineDecision[] lines)
    {
        for (int loser = 0; loser < lines.Length; loser++)
        {
            if (lines[loser].Removal is not { Similar: true } removal)
            {
                continue;
            }

            int winner = removal.CoveringLines[0];
            HashSet<string> held = [.. SelectedFaces(winner).Select(static face => face.Key)];
            // A face at the position of a winner's face (geometric twin, any Id) is a duplicate, not a new face: it is not taken,
            // the same as CanAdoptTransferredFaces does not measure it.
            double[] heldMm = lines[winner].Line.ProjectFacePositionsMm([.. SelectedFaces(winner).Select(static face => face.AlongMm)], lines[winner].Line.Direction);
            Face[] candidates = [.. SelectedFaces(loser).Where(face => face.Host != WitnessHost.Along && !held.Contains(face.Key))];
            double[] candidateMm = lines[loser].Line.ProjectFacePositionsMm([.. candidates.Select(static face => face.AlongMm)], lines[winner].Line.Direction);
            Face[] takenFaces = [.. candidates.Where((_, index) => !heldMm.Any(mm => FaceDuplicateRule.IsGeometric(mm - candidateMm[index])))];
            DimLine stretched = lines[winner].Line.WithAdopted(takenFaces.Select(static face => ElementIdHelper.Create(face.RawId)), "dup");
            double[] takenAlongMm = lines[loser].Line.ProjectFacePositionsMm([.. takenFaces.Select(static face => face.AlongMm)], stretched.Direction);
            lines[winner] = lines[winner] with { Line = StretchToCover(stretched, takenAlongMm) };
        }

        IEnumerable<Face> SelectedFaces(int line) => lines[line].References.Selected.Faces.Select(index => inputs[line].Faces[index]);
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
        ILookup<long, PlanWallAxes.Axis>? wallAxes = null)
    {
        Decision[] references = PrepareReferenceDecisions(inputs);
        var candidates = new DuplicateLineFilter.Candidate[inputs.Count];
        var scores = new DimLineScore[inputs.Count];
        var originalIds = new long[inputs.Count][];
        var originalFaces = new string[inputs.Count][];
        var originalAlong = new double[inputs.Count][];
        var originalHostIds = new long[inputs.Count][];
        for (int i = 0; i < inputs.Count; i++)
        {
            Input input = inputs[i];
            Decision reference = references[i];
            double[] alongMm = [.. reference.Selected.Faces.Select(index => input.Faces[index].AlongMm)];
            DimensionReferenceDensity.Profile density = DimensionReferenceDensity.MeasureSpacing(alongMm);
            scores[i] = input.Line.Score!.Value with { DensityStepMm = density.StepMm, CrowdedCount = density.CrowdedCount };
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
                AlongFaces = [.. reference.Selected.Faces.Where(index => input.Faces[index].Host == WitnessHost.Along)
                    .Select(index => input.Faces[index].Key).Distinct()],
            };
            originalIds[i] = [.. reference.Original.Ids];
            Face[] original = DistinctFaces(input, reference.Original.Faces);
            originalFaces[i] = [.. original.Select(static face => face.Key)];
            originalAlong[i] = [.. original.Select(static face => face.AlongMm)];
            originalHostIds[i] = [.. original.Select(static face => face.RawId)];
        }

        DuplicateLineFilter.CandidateDecision[]? decisions = selectDuplicates ? DuplicateLineFilter.SelectSurvivingLines(candidates, wallAxes) : null;
        DimLine[] lines = [.. inputs.Select(static input => input.Line)];
        var diagnostics = DuplicateLineFilter.CountGeometricDuplicates([.. Enumerable.Range(0, inputs.Count).Select(i =>
            new DuplicateLineFilter.Candidate(originalIds[i], originalFaces[i], scores[i].Total, lines[i].TraceId, lines[i]) { FaceAlongMm = originalAlong[i], FaceHostIds = originalHostIds[i] })]);
        var result = new LineDecision[inputs.Count];
        for (int i = 0; i < inputs.Count; i++)
        {
            Input input = inputs[i];
            Decision reference = references[i];
            Dictionary<long, string> miss = input.Miss is null ? [] : input.Miss
                .Where(pair => reference.Selected.Ids.Contains(pair.Key)).ToDictionary(static pair => pair.Key, static pair => pair.Value);
            UpdateMissing(input.Faces, reference.Selected.Faces, reference.Dropped, miss, static face => face.RawId);
            DimLine marked = input.Line with
            {
                Score = scores[i],
                DuplicateFaces = diagnostics.Counts[i],
                DuplicateWith = [.. diagnostics.Partners[i].Select(index => inputs[index].Line.TraceId).OrderBy(static id => id)],
                CrossingFaceReferences = references[i].CrossingFaces,
                CornerFaceReferences = references[i].CornerFaces,
            };
            result[i] = new LineDecision(marked, reference, decisions?[i].Removal, miss);
        }

        return result;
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
            if (keptHosts.Contains(rawId))
            {
                continue;
            }

            string? reason = dropped?[index];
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
                    .Where(face => input.Line.Adopted.TryGetValue(face.RawId, out string? why) && why == "corner")
                    .Select(static face => face.Key).Distinct()],
            };

            List<int> Collect(IReadOnlyList<long> ids)
            {
                Array.Clear(reasons, 0, reasons.Length);
                int[] indices = [.. Enumerable.Range(0, input.Faces.Length).Where(index => ids.Contains(input.Faces[index].RawId))];
                DimensionFacePick[] picks = [.. indices.Select(index => input.Faces[index].Pick)];
                var rejected = new string?[indices.Length];
                double minAlong = picks.Length == 0 ? 0 : picks.Min(static pick => pick.Along);
                double maxAlong = picks.Length == 0 ? 0 : picks.Max(static pick => pick.Along);
                bool[] protectedFaces = [.. indices.Select(index => input.Faces[index].CrossesLine && input.Faces[index].Host == WitnessHost.Crossing
                    && input.Faces[index].Pick.Along > minAlong && input.Faces[index].Pick.Along < maxAlong)];
                IReadOnlyList<int> kept = DimensionFacePick.SelectUsableFaces(picks, DimensionThresholds.FaceMatchMm, rejected, protectedFaces: protectedFaces);
                for (int k = 0; k < indices.Length; k++)
                {
                    reasons[indices[k]] = rejected[k];
                }

                return [.. kept.Select(index => indices[index])];
            }
        }

        return decisions;
    }
}
