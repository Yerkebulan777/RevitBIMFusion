using AutoDimensionModule.Models;
using AutoDimensionModule.Core;

namespace AutoDimensionModule.Services;

internal static class DimensionReferenceSelection
{
    internal readonly record struct Result<T>(IReadOnlyList<long> Ids, List<T> Faces, bool UsesParallelFallback);

    internal readonly record struct Face(string Key, long RawId, DimensionFacePick Pick, bool CrossesLine);
    internal sealed record Input(DimLine Line, IReadOnlyList<long> BoundIds, Face[] Faces);
    internal sealed record Decision(Result<int> Original, Result<int> Selected, string[] CrossingFaces, string[] ExcludedFaces, string?[] Dropped)
    {
        internal string[] CornerFaces { get; init; } = [];
    }

    internal sealed record LineDecision(Decision References, DuplicateLineFilter.Removal? Removal, int ReferenceFaceCount, int DuplicateFaces, int[] DuplicateWith);

    // Удаление читает выбранные грани, диагностика — исходный снимок до исключений.
    internal static LineDecision[] Evaluate(IReadOnlyList<Input> inputs)
    {
        Decision[] references = Prepare(inputs);
        var candidates = new DuplicateLineFilter.Candidate[inputs.Count];
        var originalIds = new long[inputs.Count][];
        var originalFaces = new string[inputs.Count][];
        for (int i = 0; i < inputs.Count; i++)
        {
            Input input = inputs[i];
            Decision reference = references[i];
            string[] faces = [.. reference.Selected.Faces.Where(index => !input.Faces[index].Pick.IsGrid)
                .Select(index => input.Faces[index].Key).Distinct()];
            candidates[i] = new DuplicateLineFilter.Candidate([.. reference.Selected.Ids], faces, input.Line.Score!.Value.Total, input.Line.TraceId)
            {
                CrossingFaces = reference.CrossingFaces,
            };
            originalIds[i] = [.. reference.Original.Ids];
            originalFaces[i] = [.. reference.Original.Faces.Where(index => !input.Faces[index].Pick.IsGrid)
                .Select(index => input.Faces[index].Key).Distinct()];
        }

        DuplicateLineFilter.CandidateDecision[] decisions = DuplicateLineFilter.Apply(candidates);
        var diagnostics = ReferenceLedger.CountSharedDuplicates(originalIds, originalFaces);
        return [.. Enumerable.Range(0, inputs.Count).Select(i => new LineDecision(
            references[i], decisions[i].Removal, originalFaces[i].Length, diagnostics.Counts[i],
            [.. diagnostics.Partners[i].Select(index => inputs[index].Line.TraceId).OrderBy(static id => id)]))];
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
