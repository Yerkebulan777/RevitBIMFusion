using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

/// <summary>Классификация собственной копии (та же provenance-метка) относительно планируемой цепочки.</summary>
internal static class DimensionCopyDuplicateDetector
{
    internal static DimensionCopyStatus? Classify(
        CopyChainSignature planned,
        CopyChainSignature? existing,
        string? existingSource,
        string plannedSource,
        DimensionCopyTolerances tolerances)
    {
        if (existingSource is null || !string.Equals(existingSource, plannedSource, StringComparison.Ordinal))
        {
            return null;
        }

        // Своя provenance-метка важнее нечитаемой геометрии: дубликат хуже спокойного пропуска.
        return existing is null || DimensionCopyGeometry.SameSignature(planned, existing, tolerances)
            ? DimensionCopyStatus.AlreadyPresent
            : DimensionCopyStatus.OutdatedCopy;
    }
}
