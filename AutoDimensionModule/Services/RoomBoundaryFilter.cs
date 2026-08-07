using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Единый отсев finish-границ, в два прохода по обе стороны от offset+merge (шаг 8 → RoomLineMerger):
/// <see cref="ApplyCategoryFilter"/> — до offset, на сырых (по одному элементу) сегментах, утеплитель — всегда оставить;
/// <see cref="ApplyGeometricFilter"/> — после жадного merge офсетнутых линий, по итоговой длине (short/sharedSmall).
/// </summary>
public static class RoomBoundaryFilter
{
    private static readonly ElementId _roomSeparationCategoryId = new(BuiltInCategory.OST_RoomSeparationLines);
    private static readonly ElementId _structuralColumnCategoryId = new(BuiltInCategory.OST_StructuralColumns);

    private static readonly double _minMergedBoundaryLength =
        UnitManager.MmToFoot(DimensionThresholds.MinMergedBoundaryMm);

    private static readonly double _sharedLengthTolerance =
        UnitManager.MmToFoot(DimensionThresholds.SharedBoundaryLengthToleranceMm);

    public sealed record CategoryResult(
        IReadOnlyList<RoomBoundarySegment> Segments,
        int KeptInsulation,
        int FilteredSeparation,
        int FilteredColumn,
        int FilteredCurtain,
        int FilteredHidden,
        int FilteredThin,
        int FilteredTemporary);

    public sealed record GeometricResult(
        IReadOnlyList<RoomLine> Lines,
        int FilteredShort,
        int FilteredSharedSmall);

    // Причина категориального отсева по элементу сегмента (правила 2–7); None — элемент прошёл.
    private enum CategoryRejection { None, Separation, Column, Curtain, Hidden, Thin, Temporary }

    /// <summary>Категориальный отсев сырых (по одному элементу) finish-сегментов, до offset: утеплитель → категории.</summary>
    public static CategoryResult ApplyCategoryFilter(
        IReadOnlyList<RoomBoundarySegment> rawSegments,
        View view,
        Dictionary<ElementId, Element?> elementCache,
        ILogger? logger = null)
    {
        if (rawSegments.Count == 0)
        {
            return new CategoryResult([], 0, 0, 0, 0, 0, 0, 0);
        }

        Document doc = view.Document;

        var kept = new List<RoomBoundarySegment>(rawSegments.Count);
        int keptInsulation = 0;
        int separation = 0, column = 0, curtain = 0, hidden = 0, thin = 0, temporary = 0;

        foreach (RoomBoundarySegment segment in rawSegments)
        {
            Element? element = RoomBoundaryCollector.GetCachedElement(segment.BoundaryElementId, doc, elementCache);

            // Утеплитель — глобальное исключение: всегда оставить, проверяется раньше любого отсева.
            if (element is Wall insulationWall && WallModelGroupHelper.IsInsulationWall(insulationWall))
            {
                keptInsulation++;
                kept.Add(segment);
                continue;
            }

            switch (GetCategoryRejection(element, view))
            {
                case CategoryRejection.None: kept.Add(segment); break;
                case CategoryRejection.Separation: separation++; break;
                case CategoryRejection.Column: column++; break;
                case CategoryRejection.Curtain: curtain++; break;
                case CategoryRejection.Hidden: hidden++; break;
                case CategoryRejection.Thin: thin++; break;
                case CategoryRejection.Temporary: temporary++; break;
            }
        }

        return new CategoryResult(kept, keptInsulation, separation, column, curtain, hidden, thin, temporary);
    }

    /// <summary>Геометрический отсев уже смерженных (после offset) линий: short → sharedSmall,
    /// по итоговой длине и по комнате/элементу доминанты (самый длинный исходный сегмент линии).</summary>
    public static GeometricResult ApplyGeometricFilter(IReadOnlyList<RoomLine> mergedLines, ILogger? logger = null)
    {
        if (mergedLines.Count == 0)
        {
            return new GeometricResult([], 0, 0);
        }

        Dictionary<ElementId, List<RoomLine>> byBoundaryElement = mergedLines
            .Where(static line => line.Dominant.BoundaryElementId != ElementId.InvalidElementId)
            .GroupBy(static line => line.Dominant.BoundaryElementId)
            .ToDictionary(static g => g.Key, static g => g.ToList());

        var final = new List<RoomLine>(mergedLines.Count);
        int filteredShort = 0, filteredSharedSmall = 0;

        foreach (RoomLine line in mergedLines)
        {
            double length = line.AlongMax - line.AlongMin;

            if (length < _minMergedBoundaryLength)
            {
                filteredShort++;
                continue;
            }

            if (UnitManager.FootSqToMeterSq(line.Dominant.Room.Area) < DimensionThresholds.SmallRoomAreaM2
                && TryFindMatchingOppositeSide(byBoundaryElement, line) is not null)
            {
                filteredSharedSmall++;
                continue;
            }

            final.Add(line);
        }

        return new GeometricResult(final, filteredShort, filteredSharedSmall);
    }

    // Категориальный отсев по элементу сегмента: раздел/колонна → витраж/скрыт/тонк/врем для стен.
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

    /// <summary>Линия той же стены со стороны другого помещения с совпадающей длиной (в пределах допуска).</summary>
    private static RoomLine? TryFindMatchingOppositeSide(
        Dictionary<ElementId, List<RoomLine>> byBoundaryElement,
        RoomLine line)
    {
        if (!byBoundaryElement.TryGetValue(line.Dominant.BoundaryElementId, out List<RoomLine>? siblings))
        {
            return null;
        }

        double length = line.AlongMax - line.AlongMin;

        foreach (RoomLine sibling in siblings)
        {
            if (sibling.Dominant.Room.Id != line.Dominant.Room.Id
                && Math.Abs((sibling.AlongMax - sibling.AlongMin) - length) <= _sharedLengthTolerance)
            {
                return sibling;
            }
        }

        return null;
    }
}
