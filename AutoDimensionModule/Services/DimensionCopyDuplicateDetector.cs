using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

internal sealed record CopyExistingChain(long DimensionId, string? SourceKey, CopyChainSignature? Signature, CopySpan? Span);

/// <summary>Выбор существующего размера, который предотвращает создание копии цепочки.</summary>
internal static class DimensionCopyDuplicateDetector
{
    /// <summary>
    /// Своя копия того же источника — по подписи (уже есть / устарела), независимо от расстояния.
    /// Любой параллельный размер на той же линии (поперёк ±PositionFt, концы вдоль ±NearbyFt) — тоже «уже есть».
    /// Чужой параллельный размер рядом с планируемой линией — пропуск. Приоритет: уже есть, устарела, рядом.
    /// </summary>
    internal static DimensionCopyStatus? FindDuplicate(
        CopyChainSignature planned,
        string plannedSource,
        CopySpan plannedSpan,
        IReadOnlyList<CopyExistingChain> existing,
        DimensionCopyTolerances tolerances,
        out long dimensionId)
    {
        dimensionId = 0;
        DimensionCopyStatus? found = null;
        foreach (CopyExistingChain candidate in existing)
        {
            DimensionCopyStatus? status = Classify(planned, candidate.Signature, candidate.SourceKey, plannedSource, tolerances);
            // Та же линия — «уже есть» независимо от метки и порядка кандидатов (в том числе поверх «устарела» у соседа).
            if (status != DimensionCopyStatus.AlreadyPresent && candidate.Span is { } span)
            {
                if (DimensionCopyGeometry.IsSameLine(plannedSpan, span, tolerances))
                {
                    status = DimensionCopyStatus.AlreadyPresent;
                }
                else if (status is null && DimensionCopyGeometry.IsNearbyParallel(plannedSpan, span, tolerances))
                {
                    status = DimensionCopyStatus.NearbyExisting;
                }
            }

            if (status is { } current && (found is null || Priority(current) > Priority(found.Value)))
            {
                found = current;
                dimensionId = candidate.DimensionId;
            }

            if (found == DimensionCopyStatus.AlreadyPresent)
            {
                break;
            }
        }

        return found;
    }

    private static int Priority(DimensionCopyStatus status) => status switch
    {
        DimensionCopyStatus.AlreadyPresent => 3,
        DimensionCopyStatus.OutdatedCopy => 2,
        _ => 1,
    };

    private static DimensionCopyStatus? Classify(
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
