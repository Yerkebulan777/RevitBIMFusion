using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

/// <summary>Классификация уже существующего размера целевого вида относительно планируемой цепочки.</summary>
internal static class DimensionCopyDuplicateDetector
{
    internal static DimensionCopyStatus? Classify(
        CopyChainSignature planned,
        CopyChainSignature? existing,
        string? existingSource,
        string plannedSource,
        DimensionCopyTolerances tolerances)
    {
        bool ownCopy = existingSource is not null && string.Equals(existingSource, plannedSource, StringComparison.Ordinal);
        if (ownCopy)
        {
            // Своя provenance-метка важнее нечитаемой геометрии: дубликат хуже спокойного пропуска.
            return existing is null
                ? DimensionCopyStatus.AlreadyPresent
                : DimensionCopyGeometry.SameSignature(planned, existing, tolerances)
                    ? DimensionCopyStatus.AlreadyPresent
                    : DimensionCopyStatus.OutdatedCopy;
        }

        return existing is not null && DimensionCopyGeometry.SameSignature(planned, existing, tolerances)
            ? DimensionCopyStatus.ExistingEquivalent
            : null;
    }
}
