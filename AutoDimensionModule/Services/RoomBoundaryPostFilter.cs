using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Шаг 2b' (AutoDimension.md §2b'): доменные правила отсечения finish-линий после merge.
/// Утеплитель (<see cref="WallInsulationHelper"/>) — всегда оставить.
/// </summary>
public static class RoomBoundaryPostFilter
{
    private static readonly double _minMergedBoundaryLength =
        UnitManager.MmToFoot(DimensionThresholds.MinMergedBoundaryMm);

    private static readonly double _thinWallMaxWidthFoot =
        UnitManager.MmToFoot(DimensionThresholds.RoomBoundingWallMinWidthMm);

    private static readonly double _sharedLengthTolerance =
        UnitManager.MmToFoot(DimensionThresholds.SharedBoundaryLengthToleranceMm);

    public sealed record Result(
        IReadOnlyList<RoomBoundarySegment> Segments,
        int KeptInsulation,
        int FilteredShort,
        int FilteredHiddenThin,
        int FilteredSharedSmall);

    /// <summary>
    /// Фильтрует merged finish-линии по правилам AutoDimension.md §2b' (утеплитель → short → hiddenThin → sharedSmall).
    /// </summary>
    public static Result Apply(
        IReadOnlyList<RoomBoundarySegment> mergedSegments,
        View view,
        Dictionary<ElementId, Element?> elementCache,
        ILogger? logger = null)
    {
        if (mergedSegments.Count == 0)
        {
            return new Result([], 0, 0, 0, 0);
        }

        Document doc = view.Document;
        Dictionary<ElementId, List<RoomBoundarySegment>> byBoundaryElement = GroupByBoundaryElement(mergedSegments);

        var kept = new List<RoomBoundarySegment>(mergedSegments.Count);
        int keptInsulation = 0;
        int filteredShort = 0;
        int filteredHiddenThin = 0;
        int filteredSharedSmall = 0;

        foreach (RoomBoundarySegment segment in mergedSegments)
        {
            Wall? wall = TryGetWall(doc, segment.BoundaryElementId, elementCache);

            if (wall is not null && WallInsulationHelper.IsInsulationWall(wall))
            {
                keptInsulation++;
                kept.Add(segment);
                continue;
            }

            if (segment.Segment.Length < _minMergedBoundaryLength)
            {
                filteredShort++;
                logger?.LogDebug(
                    "Room {RoomNumber} ({RoomId}): сегмент {LengthMm:F0} мм < {MinMm} мм — short",
                    segment.Room.Number,
                    segment.Room.Id,
                    UnitManager.FootToMm(segment.Segment.Length),
                    DimensionThresholds.MinMergedBoundaryMm);
                continue;
            }

            if (wall is not null
                && wall.IsHidden(view)
                && wall.Width < _thinWallMaxWidthFoot)
            {
                filteredHiddenThin++;
                logger?.LogDebug(
                    "Room {RoomNumber} ({RoomId}): скрытая тонкая стена {WallId} — hiddenThin",
                    segment.Room.Number,
                    segment.Room.Id,
                    wall.Id);
                continue;
            }

            if (UnitManager.FootSqToMeterSq(segment.Room.Area) < DimensionThresholds.SmallRoomAreaM2
                && TryFindMatchingOppositeSide(byBoundaryElement, segment) is { } twin)
            {
                filteredSharedSmall++;
                logger?.LogDebug(
                    "Room {RoomNumber} ({RoomId}): shared-стена {ElementId} в малом помещении, "
                    + "длина {LengthMm:F0} ≈ {TwinLengthMm:F0} мм у Room {TwinRoomNumber} — sharedSmall",
                    segment.Room.Number,
                    segment.Room.Id,
                    segment.BoundaryElementId,
                    UnitManager.FootToMm(segment.Segment.Length),
                    UnitManager.FootToMm(twin.Segment.Length),
                    twin.Room.Number);
                continue;
            }

            kept.Add(segment);
        }

        return new Result(kept, keptInsulation, filteredShort, filteredHiddenThin, filteredSharedSmall);
    }

    // Шаг 2b' (AutoDimension.md §2b'): группировка merged-линий по BoundaryElementId для sharedSmall.
    private static Dictionary<ElementId, List<RoomBoundarySegment>> GroupByBoundaryElement(
        IReadOnlyList<RoomBoundarySegment> segments)
    {
        return segments
            .Where(static s => s.BoundaryElementId != ElementId.InvalidElementId)
            .GroupBy(static s => s.BoundaryElementId)
            .ToDictionary(static g => g.Key, static g => g.ToList());
    }

    /// <summary>
    /// Линия той же стены со стороны другого помещения (шаг 2b', sharedSmall; AutoDimension.md §2b'),
    /// длина которой совпадает в пределах
    /// <see cref="DimensionThresholds.SharedBoundaryLengthToleranceMm"/>.
    /// Разные длины — граница малого помещения несёт свою информацию, её оставляем.
    /// </summary>
    private static RoomBoundarySegment? TryFindMatchingOppositeSide(
        Dictionary<ElementId, List<RoomBoundarySegment>> byBoundaryElement,
        RoomBoundarySegment segment)
    {
        if (!byBoundaryElement.TryGetValue(segment.BoundaryElementId, out List<RoomBoundarySegment>? siblings))
        {
            return null;
        }

        double length = segment.Segment.Length;

        foreach (RoomBoundarySegment sibling in siblings)
        {
            if (sibling.Room.Id != segment.Room.Id
                && Math.Abs(sibling.Segment.Length - length) <= _sharedLengthTolerance)
            {
                return sibling;
            }
        }

        return null;
    }

    private static Wall? TryGetWall(Document doc, ElementId elementId, Dictionary<ElementId, Element?> elementCache) =>
        RoomBoundaryCollector.GetCachedElement(elementId, doc, elementCache) as Wall;
}
