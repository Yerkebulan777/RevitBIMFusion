using AutoDimensionModule.Models;
using AutoDimensionModule.Core;

namespace AutoDimensionModule.Services;

internal static class DimensionReferenceSelection
{
    internal readonly record struct Result<T>(IReadOnlyList<long> Ids, List<T> Faces, bool UsesParallelFallback);

    internal readonly record struct Face(string Key, long RawId, DimensionFacePick Pick, bool CrossesLine)
    {
        internal double AlongMm { get; init; } = Pick.Along;
        internal WitnessHost Host { get; init; } = WitnessHost.Other;
    }

    internal sealed record Input(DimLine Line, IReadOnlyList<long> BoundIds, Face[] Faces)
    {
        internal IReadOnlyDictionary<long, string>? Miss { get; init; }
    }

    internal sealed record Decision(Result<int> Original, Result<int> Selected, string[] CrossingFaces, string[] ExcludedFaces, string?[] Dropped)
    {
        internal string[] CornerFaces { get; init; } = [];
    }

    internal sealed record LineDecision(DimLine Line, Decision References, DuplicateLineFilter.Removal? Removal, Dictionary<long, string> Miss);
    internal sealed record Batch(LineDecision[] Lines, List<DimLine> Rooms, List<DimLine> Perimeter);

    internal static Batch SelectLinesAndReferences(IReadOnlyList<Input> inputs, int roomCount, bool filterEnabled)
    {
        LineDecision[] lines = EvaluateLineCandidates(inputs);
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

    internal static LineDecision[] EvaluateLineCandidates(IReadOnlyList<Input> inputs)
    {
        Decision[] references = PrepareReferenceDecisions(inputs);
        var candidates = new DuplicateLineFilter.Candidate[inputs.Count];
        var scores = new DimLineScore[inputs.Count];
        var originalIds = new long[inputs.Count][];
        var originalFaces = new string[inputs.Count][];
        for (int i = 0; i < inputs.Count; i++)
        {
            Input input = inputs[i];
            Decision reference = references[i];
            double[] alongMm = [.. reference.Selected.Faces.Select(index => input.Faces[index].AlongMm)];
            DimensionReferenceDensity.Profile density = DimensionReferenceDensity.MeasureSpacing(alongMm);
            scores[i] = input.Line.Score!.Value with { DensityStepMm = density.StepMm, CrowdedCount = density.CrowdedCount };
            string[] faces = [.. reference.Selected.Faces.Where(index => !input.Faces[index].Pick.IsGrid)
                .Select(index => input.Faces[index].Key).Distinct()];
            candidates[i] = new DuplicateLineFilter.Candidate([.. reference.Selected.Ids], faces, scores[i].Total, input.Line.TraceId, input.Line)
            {
                CrossingFaces = reference.CrossingFaces,
                CornerFaces = reference.CornerFaces,
            };
            originalIds[i] = [.. reference.Original.Ids];
            originalFaces[i] = [.. reference.Original.Faces.Where(index => !input.Faces[index].Pick.IsGrid)
                .Select(index => input.Faces[index].Key).Distinct()];
        }

        DuplicateLineFilter.CandidateDecision[] decisions = DuplicateLineFilter.SelectSurvivingLines(candidates);
        DimLine[] lines = [.. inputs.Select(static input => input.Line)];
        var diagnostics = ReferenceLedger.CountSharedDuplicates(originalIds, originalFaces, lines);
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
                ReferenceFaceCount = originalFaces[i].Length,
                DuplicateFaces = diagnostics.Counts[i],
                DuplicateWith = [.. diagnostics.Partners[i].Select(index => inputs[index].Line.TraceId).OrderBy(static id => id)],
                CrossingFaceReferences = references[i].CrossingFaces,
                CornerFaceReferences = references[i].CornerFaces,
            };
            result[i] = new LineDecision(marked, reference, decisions[i].Removal, miss);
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
            Result<int> selected = CollectSelectedReferences(input.Line, input.BoundIds, Collect);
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
                IReadOnlyList<int> kept = DimensionFacePick.SelectUsableFaces(picks, DimensionThresholds.NearbyParallelFaceMm, rejected, protectedFaces: protectedFaces);
                for (int k = 0; k < indices.Length; k++)
                {
                    reasons[indices[k]] = rejected[k];
                }

                return [.. kept.Select(index => indices[index])];
            }
        }

        return decisions;
    }

    internal static Result<T> CollectSelectedReferences<T>(DimLine line, IReadOnlyList<long> ids, Func<IReadOnlyList<long>, List<T>> collect, List<T>? primaryFaces = null)
    {
        List<T> faces = primaryFaces ?? collect(ids);
        bool usesFallback = faces.Count < 2 && line.PerpendicularOnly && line.StrippedIds.Count > 0;
        if (usesFallback)
        {
            ids = [.. ids.Union(line.StrippedIds)];
            faces = collect(ids);
        }

        return new Result<T>(ids, faces, usesFallback);
    }
}
