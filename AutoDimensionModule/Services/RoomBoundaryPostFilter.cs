using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Шаг 2b (после merge): доменные правила отсечения finish-линий.
/// Утеплитель (<see cref="WallInsulationHelper"/>) — всегда оставить.
/// </summary>
public static class RoomBoundaryPostFilter
{
    private static readonly double _minMergedBoundaryLength =
        UnitManager.MmToFoot(PlanDimensionThresholds.MinMergedBoundaryMm);

    private static readonly double _thinWallMaxWidthFoot =
        UnitManager.MmToFoot(PlanDimensionThresholds.RoomBoundingWallMinWidthMm);

    public sealed record Result(
        IReadOnlyList<RoomBoundarySegment> Segments,
        int KeptInsulation,
        int FilteredShort,
        int FilteredHiddenThin,
        int FilteredSharedSmall);

    /// <summary>
    /// Фильтрует merged finish-линии по правилам AutoDimension.md §2b.
    /// </summary>
    public static Result Apply(
        IReadOnlyList<RoomBoundarySegment> mergedSegments,
        View view,
        ILogger? logger = null)
    {
        if (mergedSegments.Count == 0)
        {
            return new Result([], 0, 0, 0, 0);
        }

        Document doc = view.Document;
        HashSet<ElementId> sharedBoundaryIds = BuildSharedBoundaryIds(mergedSegments);

        var kept = new List<RoomBoundarySegment>(mergedSegments.Count);
        int keptInsulation = 0;
        int filteredShort = 0;
        int filteredHiddenThin = 0;
        int filteredSharedSmall = 0;

        foreach (RoomBoundarySegment segment in mergedSegments)
        {
            Wall? wall = TryGetWall(doc, segment.BoundaryElementId);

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
                    PlanDimensionThresholds.MinMergedBoundaryMm);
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

            if (UnitManager.FootSqToMeterSq(segment.Room.Area) < PlanDimensionThresholds.SmallRoomAreaM2
                && sharedBoundaryIds.Contains(segment.BoundaryElementId))
            {
                filteredSharedSmall++;
                logger?.LogDebug(
                    "Room {RoomNumber} ({RoomId}): shared-стена {ElementId} в малом помещении — sharedSmall",
                    segment.Room.Number,
                    segment.Room.Id,
                    segment.BoundaryElementId);
                continue;
            }

            kept.Add(segment);
        }

        return new Result(kept, keptInsulation, filteredShort, filteredHiddenThin, filteredSharedSmall);
    }

    private static HashSet<ElementId> BuildSharedBoundaryIds(IReadOnlyList<RoomBoundarySegment> segments)
    {
        var shared = new HashSet<ElementId>();

        foreach (IGrouping<ElementId, RoomBoundarySegment> byElement in segments
                     .Where(static s => s.BoundaryElementId != ElementId.InvalidElementId)
                     .GroupBy(static s => s.BoundaryElementId))
        {
            int distinctRooms = byElement.Select(static s => s.Room.Id).Distinct().Count();

            if (distinctRooms > 1)
            {
                _ = shared.Add(byElement.Key);
            }
        }

        return shared;
    }

    private static Wall? TryGetWall(Document doc, ElementId elementId)
    {
        if (elementId == ElementId.InvalidElementId)
        {
            return null;
        }

        return doc.GetElement(elementId) as Wall;
    }
}
