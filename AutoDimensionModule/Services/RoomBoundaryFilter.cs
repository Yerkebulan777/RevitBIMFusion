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

    /// <summary>Фильтрует merged finish-линии: утеплитель → категории («все или ничего» по элементам группы) → short → sharedSmall.</summary>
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

        // Pass 1 — категориальный отсев («все или ничего» по элементам группы) + выбор самого
        // валидного элемента представителем. Группировка для sharedSmall строится ПОСЛЕ этого
        // прохода (pass 2), по финальным id представителей: если группировать по исходным id
        // доминант до подмены, twin по подменённому id не найдётся (дедуп малых комнат молча
        // пропускается), а в редком случае совпадёт с чужой линией.
        var kept = new List<RoomBoundarySegment>(mergedSegments.Count);
        int keptInsulation = 0;
        int separation = 0, column = 0, curtain = 0, hidden = 0, thin = 0, temporary = 0;

        foreach (RoomBoundarySegment segment in mergedSegments)
        {
            // У merged-линии может быть несколько элементов (группа из разных граней);
            // у сырого сегмента — ровно один. Категориальный отсев — «все или ничего»:
            // линия теряется только если ВСЕ элементы группы отвергаются.
            IReadOnlyList<ElementId> elementIds = segment.BoundaryElementIds.Count > 0
                ? segment.BoundaryElementIds
                : [segment.BoundaryElementId];

            // Утеплитель — глобальное исключение: если хоть один элемент группы — утеплитель, оставить.
            // Представитель здесь не подменяется на «самый валидный»: линия сохранена исключением,
            // и id доминанты остаётся (как до рефакторинга) — на отсев это не влияет, downstream
            // (refs к грани) в редком случае колонны-доминанты получает id колонны, приемлемо.
            if (elementIds.Any(id => RoomBoundaryCollector.GetCachedElement(id, doc, elementCache) is Wall insulationWall
                                     && WallModelGroupHelper.IsInsulationWall(insulationWall)))
            {
                keptInsulation++;
                kept.Add(segment);
                continue;
            }

            // Самый валидный элемент группы — представитель линии. Приоритет у элемента-доминанты
            // (самый длинный сегмент, BoundaryElementId): если он проходит категории, линия живёт с ним.
            // InvalidElementId (candidate == null) проходит категории, но как представитель не годится —
            // берётся первый реальный валидный элемент группы.
            Element? validElement = null;
            CategoryRejection dominantRejection = CategoryRejection.None;
            bool anyValid = false;

            foreach (ElementId elementId in elementIds)
            {
                Element? candidate = RoomBoundaryCollector.GetCachedElement(elementId, doc, elementCache);
                CategoryRejection rejection = GetCategoryRejection(candidate, view);

                if (rejection != CategoryRejection.None)
                {
                    if (elementId == segment.BoundaryElementId)
                    {
                        dominantRejection = rejection;
                    }

                    continue;
                }

                anyValid = true;

                if (candidate is null)
                {
                    continue;
                }

                if (elementId == segment.BoundaryElementId || validElement is null)
                {
                    validElement = candidate;
                }

                if (elementId == segment.BoundaryElementId)
                {
                    break;
                }
            }

            if (!anyValid)
            {
                // Вся группа отвергается — по категории доминанты (самого длинного сегмента).
                // Сюда !anyValid доходит только когда доминанта отвергнута: элемент без id (null)
                // категорий не имеет (None) и уже сам по себе дал бы anyValid == true.
                switch (dominantRejection)
                {
                    case CategoryRejection.Separation: separation++; continue;
                    case CategoryRejection.Column: column++; continue;
                    case CategoryRejection.Curtain: curtain++; continue;
                    case CategoryRejection.Hidden: hidden++; continue;
                    case CategoryRejection.Thin: thin++; continue;
                    case CategoryRejection.Temporary: temporary++; continue;
                }

                continue;
            }

            // Представителем линии становится самый валидный элемент группы — чтобы downstream
            // (sharedSmall, refs к грани) работал по реальной стене, а не по случайной грани колонны.
            kept.Add(segment with { BoundaryElementId = validElement?.Id ?? segment.BoundaryElementId });
        }

        // Pass 2 — геометрические правила (short, sharedSmall) по финальным представителям.
        Dictionary<ElementId, List<RoomBoundarySegment>> byBoundaryElement = GroupByBoundaryElement(kept);

        var final = new List<RoomBoundarySegment>(kept.Count);
        int filteredShort = 0, filteredSharedSmall = 0;

        foreach (RoomBoundarySegment segment in kept)
        {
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

            final.Add(segment);
        }

        return new Result(final, keptInsulation, separation, column, curtain, hidden, thin, temporary, filteredShort, filteredSharedSmall);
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
