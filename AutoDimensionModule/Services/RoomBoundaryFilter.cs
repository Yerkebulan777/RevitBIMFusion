using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Единый отсев finish-границ после merge коллинеарных линий внутри комнаты; утеплитель — всегда оставить.</summary>
public static class RoomBoundaryFilter
{
    private static readonly ElementId _roomSeparationCategoryId = new(BuiltInCategory.OST_RoomSeparationLines);
    private static readonly ElementId _structuralColumnCategoryId = new(BuiltInCategory.OST_StructuralColumns);

    private static readonly double _minMergedBoundaryLength =
        UnitManager.MmToFoot(DimensionThresholds.MinMergedBoundaryMm);

    private static readonly double _sharedLengthTolerance =
        UnitManager.MmToFoot(DimensionThresholds.SharedBoundaryLengthToleranceMm);

    public sealed record Result(
        IReadOnlyList<RoomBoundarySegment> Segments,
        int KeptInsulation,
        int FilteredSeparation,
        int FilteredColumn,
        int FilteredCurtain,
        int FilteredHidden,
        int FilteredThin,
        int FilteredTemporary,
        int FilteredShort,
        int FilteredSharedSmall);

    // Причина категориального отсева по элементу merged-линии (правила 2–7); None — элемент прошёл.
    private enum CategoryRejection { None, Separation, Column, Curtain, Hidden, Thin, Temporary }

    /// <summary>Фильтрует merged finish-линии: утеплитель → раздел/колонна/витраж/скрыт/тонк/врем → short → sharedSmall.</summary>
    public static Result Apply(
        IReadOnlyList<RoomBoundarySegment> mergedSegments,
        View view,
        Dictionary<ElementId, Element?> elementCache,
        ILogger? logger = null)
    {
        if (mergedSegments.Count == 0)
        {
            return new Result([], 0, 0, 0, 0, 0, 0, 0, 0, 0);
        }

        Document doc = view.Document;
        Dictionary<ElementId, List<RoomBoundarySegment>> byBoundaryElement = GroupByBoundaryElement(mergedSegments);

        var kept = new List<RoomBoundarySegment>(mergedSegments.Count);
        int keptInsulation = 0;
        int separation = 0, column = 0, curtain = 0, hidden = 0, thin = 0, temporary = 0;
        int filteredShort = 0, filteredSharedSmall = 0;

        foreach (RoomBoundarySegment segment in mergedSegments)
        {
            Element? element = RoomBoundaryCollector.GetCachedElement(segment.BoundaryElementId, doc, elementCache);

            // Утеплитель — глобальное исключение: всегда оставить, раньше любой проверки.
            if (element is Wall insulationWall && WallModelGroupHelper.IsInsulationWall(insulationWall))
            {
                keptInsulation++;
                kept.Add(segment);
                continue;
            }

            switch (GetCategoryRejection(element, view))
            {
                case CategoryRejection.Separation: separation++; continue;
                case CategoryRejection.Column: column++; continue;
                case CategoryRejection.Curtain: curtain++; continue;
                case CategoryRejection.Hidden: hidden++; continue;
                case CategoryRejection.Thin: thin++; continue;
                case CategoryRejection.Temporary: temporary++; continue;
            }

            if (segment.Segment.Length < _minMergedBoundaryLength)
            {
                filteredShort++;
                continue;
            }

            if (UnitManager.FootSqToMeterSq(segment.Room.Area) < DimensionThresholds.SmallRoomAreaM2
                && TryFindMatchingOppositeSide(byBoundaryElement, segment) is not null)
            {
                filteredSharedSmall++;
                continue;
            }

            kept.Add(segment);
        }

        return new Result(kept, keptInsulation, separation, column, curtain, hidden, thin, temporary, filteredShort, filteredSharedSmall);
    }

    // Категориальный отсев по элементу merged-линии: раздел/колонна → витраж/скрыт/тонк/врем для стен.
    private static CategoryRejection GetCategoryRejection(Element? element, View view)
    {
        ElementId? categoryId = element?.Category?.Id;

        if (categoryId == _roomSeparationCategoryId)
        {
            return CategoryRejection.Separation;
        }

        if (categoryId == _structuralColumnCategoryId)
        {
            return CategoryRejection.Column;
        }

        if (element is not Wall wall)
        {
            return CategoryRejection.None;
        }

        if (wall.WallType?.Kind == WallKind.Curtain)
        {
            return CategoryRejection.Curtain;
        }

        if (wall.IsHidden(view))
        {
            return CategoryRejection.Hidden;
        }

        if (UnitManager.FootToWholeMm(wall.Width) < DimensionThresholds.RoomBoundingWallMinWidthMm)
        {
            return CategoryRejection.Thin;
        }

        if (WallModelGroupHelper.IsTemporaryStructureWall(wall))
        {
            return CategoryRejection.Temporary;
        }

        return CategoryRejection.None;
    }

    // Группировка merged-линий по BoundaryElementId для sharedSmall.
    private static Dictionary<ElementId, List<RoomBoundarySegment>> GroupByBoundaryElement(
        IReadOnlyList<RoomBoundarySegment> segments)
    {
        return segments
            .Where(static s => s.BoundaryElementId != ElementId.InvalidElementId)
            .GroupBy(static s => s.BoundaryElementId)
            .ToDictionary(static g => g.Key, static g => g.ToList());
    }

    /// <summary>Линия той же стены со стороны другого помещения с совпадающей длиной (в пределах допуска).</summary>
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
}
