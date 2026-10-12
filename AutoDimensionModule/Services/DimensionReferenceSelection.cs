using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

internal static class DimensionReferenceSelection
{
    internal readonly record struct Result<T>(IReadOnlyList<long> Ids, List<T> Faces, bool UsesParallelFallback);

    internal static Result<T> Collect<T>(DimLine line, IReadOnlyList<long> ids, Func<IReadOnlyList<long>, List<T>> collect, List<T>? primaryFaces = null)
    {
        List<T> faces = primaryFaces ?? collect(ids);
        if (faces.Count >= 2 || !line.PerpendicularOnly || line.StrippedIds.Count == 0)
        {
            return new Result<T>(ids, faces, false);
        }

        // Проём на конце: грани снятой параллельной стены лучше отсутствующего размера.
        long[] withParallel = [.. ids.Union(line.StrippedIds)];
        List<T> fallbackFaces = collect(withParallel);
        return new Result<T>(withParallel, fallbackFaces, true);
    }
}
