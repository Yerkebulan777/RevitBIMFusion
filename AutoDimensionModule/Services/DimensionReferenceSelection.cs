using AutoDimensionModule.Models;
using AutoDimensionModule.Core;

namespace AutoDimensionModule.Services;

internal static class DimensionReferenceSelection
{
    internal readonly record struct Result<T>(IReadOnlyList<long> Ids, List<T> Faces, bool UsesParallelFallback);

    internal readonly record struct Face(string Key, long RawId, DimensionFacePick Pick, bool CrossesLine)
    {
        // Плотность меряется по центру грани, а отбор — по обрезанной проекции Pick.Along.
        internal double AlongMm { get; init; } = Pick.Along;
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

    internal static Batch Select(IReadOnlyList<Input> inputs, int roomCount, bool filterEnabled)
    {
        LineDecision[] lines = Evaluate(inputs);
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

    // Удаление читает выбранные грани, диагностика — исходный снимок до исключений.
    internal static LineDecision[] Evaluate(IReadOnlyList<Input> inputs)
    {
        Decision[] references = Prepare(inputs);
        var candidates = new DuplicateLineFilter.Candidate[inputs.Count];
        var scores = new DimLineScore[inputs.Count];
        var originalIds = new long[inputs.Count][];
        var originalFaces = new string[inputs.Count][];
        for (int i = 0; i < inputs.Count; i++)
        {
            Input input = inputs[i];
            Decision reference = references[i];
            double[] alongMm = [.. reference.Selected.Faces.Select(index => input.Faces[index].AlongMm)];
            DimensionReferenceDensity.Profile density = DimensionReferenceDensity.Measure(alongMm);
            scores[i] = input.Line.Score!.Value with { DensityStepMm = density.StepMm, CrowdedCount = density.CrowdedCount };
            string[] faces = [.. reference.Selected.Faces.Where(index => !input.Faces[index].Pick.IsGrid)
                .Select(index => input.Faces[index].Key).Distinct()];
            candidates[i] = new DuplicateLineFilter.Candidate([.. reference.Selected.Ids], faces, scores[i].Total, input.Line.TraceId)
            {
                CrossingFaces = reference.CrossingFaces,
            };
            originalIds[i] = [.. reference.Original.Ids];
            originalFaces[i] = [.. reference.Original.Faces.Where(index => !input.Faces[index].Pick.IsGrid)
                .Select(index => input.Faces[index].Key).Distinct()];
        }

        DuplicateLineFilter.CandidateDecision[] decisions = DuplicateLineFilter.Apply(candidates);
        var diagnostics = ReferenceLedger.CountSharedDuplicates(originalIds, originalFaces);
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

    internal static Decision[] Prepare(IReadOnlyList<Input> inputs)
    {
        int count = inputs.Count;
        var original = new Result<int>[count];
        var selected = new Result<int>[count];
        var owned = new HashSet<string>[count];
        var raw = new DuplicateLineFilter.Candidate[count];
        var dropped = new string?[count][];
        for (int i = 0; i < count; i++)
        {
            Input input = inputs[i];
            original[i] = Choose(input, [], [], out _);
            owned[i] = [.. original[i].Faces.Where(index => input.Faces[index].CrossesLine).Select(index => input.Faces[index].Key)];
            long[] ids = input.Line.PerpendicularOnly ? [.. input.BoundIds.Union(input.Line.StrippedIds)] : [.. input.BoundIds];
            string[] keys = [.. input.Faces.Select(static face => face.Key).Distinct()];
            raw[i] = new DuplicateLineFilter.Candidate(ids, keys, 0, i)
            {
                CrossingFaces = [.. input.Faces.Where(static face => face.CrossesLine).Select(static face => face.Key).Distinct()],
                CornerFaces = [.. input.Faces.Where(face => input.Line.Adopted.TryGetValue(face.RawId, out string? why) && why == "corner")
                    .Select(static face => face.Key).Distinct()],
            };
        }

        string[][] excluded;
        bool addedOwner;
        // Владельцы только добавляются и сохраняют свои грани: число проходов ограничено собранными гранями.
        do
        {
            string[][] owners = [.. owned.Select(static faces => faces.ToArray())];
            excluded = DuplicateLineFilter.CrossingExclusions(raw, owners);
            addedOwner = false;
            for (int i = 0; i < count; i++)
            {
                selected[i] = Choose(inputs[i], excluded[i], owned[i], out dropped[i]);
                foreach (int index in selected[i].Faces)
                {
                    Face face = inputs[i].Faces[index];
                    if (face.CrossesLine && owned[i].Add(face.Key))
                    {
                        addedOwner = true;
                    }
                }
            }
        }
        while (addedOwner);

        return [.. Enumerable.Range(0, count).Select(i => new Decision(original[i], selected[i], [.. owned[i]], excluded[i], dropped[i])
        {
            CornerFaces = raw[i].CornerFaces,
        })];
    }

    private static Result<int> Choose(Input input, IReadOnlyList<string> excluded, HashSet<string> owned, out string?[] dropped)
    {
        var reasons = new string?[input.Faces.Length];
        bool ownsFallback = owned.Any(key => !input.Faces.Any(face => face.Key == key && input.BoundIds.Contains(face.RawId)));
        List<int>? primary = ownsFallback ? [] : null;
        Result<int> result = Collect(input.Line, input.BoundIds, Pick, primary);
        dropped = reasons;
        return result;

        List<int> Pick(IReadOnlyList<long> ids)
        {
            Array.Clear(reasons, 0, reasons.Length);
            int[] indices = [.. Enumerable.Range(0, input.Faces.Length).Where(index => ids.Contains(input.Faces[index].RawId))];
            DimensionFacePick[] picks = [.. indices.Select(index => input.Faces[index].Pick)];
            bool[] mask = [.. indices.Select(index => excluded.Contains(input.Faces[index].Key))];
            var protectedKeys = new HashSet<string>();
            bool[] protect = [.. indices.Select(index => owned.Contains(input.Faces[index].Key) && protectedKeys.Add(input.Faces[index].Key))];
            var rejected = new string?[indices.Length];
            IReadOnlyList<int> kept = DimensionFacePick.Select(picks, DimensionThresholds.NearbyParallelFaceMm, rejected, mask, protect);
            for (int i = 0; i < indices.Length; i++)
            {
                reasons[indices[i]] = rejected[i];
            }

            return [.. kept.Select(index => indices[index])];
        }
    }

    internal static Result<T> Collect<T>(DimLine line, IReadOnlyList<long> ids, Func<IReadOnlyList<long>, List<T>> collect, List<T>? primaryFaces = null)
    {
        List<T> faces = primaryFaces ?? collect(ids);
        bool usesFallback = faces.Count < 2 && line.PerpendicularOnly && line.StrippedIds.Count > 0;
        if (usesFallback)
        {
            // Проём на конце: грани снятой параллельной стены лучше отсутствующего размера.
            ids = [.. ids.Union(line.StrippedIds)];
            faces = collect(ids);
        }

        return new Result<T>(ids, faces, usesFallback);
    }
}
