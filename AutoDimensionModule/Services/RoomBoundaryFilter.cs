using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Единый отсев finish-границ, оба прохода — <b>после</b> merge (шаг 9):
/// <see cref="ApplyCategoryFilter"/> — по элементу каждой грани смерженной линии (утеплитель — всегда
/// оставить), <see cref="ApplyGeometricFilter"/> — по итоговой длине линии (short/sharedSmall).
/// До merge не отсеивается ничего: отброшенная грань внутри ряда — это дыра, которую мост merge
/// (FinishBoundaryMergeGapMm = 1000 мм) не перекрывает, если элемент шире (витраж, линия разделения),
/// и ряд разваливается на куски. Пропущенные в merge грани работают мостом, а из итоговой линии
/// уходят здесь, вместе с пересчётом along-пределов по выжившим граням.
/// </summary>
public static class RoomBoundaryFilter
{
    private static readonly ElementId _roomSeparationCategoryId = new(BuiltInCategory.OST_RoomSeparationLines);
    private static readonly ElementId _structuralColumnCategoryId = new(BuiltInCategory.OST_StructuralColumns);

    private static readonly double _minMergedBoundaryLength =
        UnitManager.MmToFoot(DimensionThresholds.MinMergedBoundaryMm);

    private static readonly double _sharedLengthTolerance =
        UnitManager.MmToFoot(DimensionThresholds.SharedBoundaryLengthToleranceMm);

    /// <param name="InsulationElementIds">Элементы-утеплители, встреченные на гранях: линия, содержащая
    /// такую грань, не участвует в short/sharedSmall (утеплитель — глобальное исключение).</param>
    public sealed record CategoryResult(
        IReadOnlyList<RoomLine> Lines,
        IReadOnlyCollection<ElementId> InsulationElementIds,
        int KeptInsulation,
        int FilteredSeparation,
        int FilteredColumn,
        int FilteredCurtain,
        int FilteredHidden,
        int FilteredThin,
        int FilteredTemporary,
        int DroppedLines);

    public sealed record GeometricResult(
        IReadOnlyList<RoomLine> Lines,
        int FilteredShort,
        int FilteredSharedSmall);

    // Причина категориального отсева по элементу сегмента (правила 2–7); None — элемент прошёл.
    private enum CategoryRejection { None, Separation, Column, Curtain, Hidden, Thin, Temporary }

    /// <summary>Категориальный отсев граней внутри уже смерженных линий: утеплитель → категории.
    /// Линия без единой выжившей грани отбрасывается целиком; у остальных along-пределы пересчитываются
    /// по выжившим граням — линия не торчит за последнюю реальную грань.</summary>
    public static CategoryResult ApplyCategoryFilter(
        IReadOnlyList<RoomLine> mergedLines,
        View view,
        Dictionary<ElementId, Element?> elementCache,
        ILogger? logger = null)
    {
        if (mergedLines.Count == 0)
        {
            return new CategoryResult([], [], 0, 0, 0, 0, 0, 0, 0, 0);
        }

        Document doc = view.Document;

        var kept = new List<RoomLine>(mergedLines.Count);
        var insulationElementIds = new HashSet<ElementId>();
        int keptInsulation = 0, droppedLines = 0;
        int separation = 0, column = 0, curtain = 0, hidden = 0, thin = 0, temporary = 0;

        foreach (RoomLine line in mergedLines)
        {
            var survivors = new List<BoundarySegmentRef>(line.Segments.Count);

            foreach (BoundarySegmentRef segment in line.Segments)
            {
                Element? element = RoomBoundaryCollector.GetCachedElement(segment.BoundaryElementId, doc, elementCache);

                // Утеплитель — глобальное исключение: всегда оставить, проверяется раньше любого отсева.
                if (element is Wall insulationWall && WallModelGroupHelper.IsInsulationWall(insulationWall))
                {
                    keptInsulation++;
                    insulationElementIds.Add(segment.BoundaryElementId);
                    survivors.Add(segment);
                    continue;
                }

                switch (GetCategoryRejection(element, view))
                {
                    case CategoryRejection.None: survivors.Add(segment); break;
                    case CategoryRejection.Separation: separation++; break;
                    case CategoryRejection.Column: column++; break;
                    case CategoryRejection.Curtain: curtain++; break;
                    case CategoryRejection.Hidden: hidden++; break;
                    case CategoryRejection.Thin: thin++; break;
                    case CategoryRejection.Temporary: temporary++; break;
                }
            }

            if (survivors.Count == 0)
            {
                droppedLines++;
                continue;
            }

            kept.Add(survivors.Count == line.Segments.Count ? line : RebuildFromSurvivors(line, survivors));
        }

        return new CategoryResult(
            kept, insulationElementIds, keptInsulation, separation, column, curtain, hidden, thin, temporary, droppedLines);
    }

    /// <summary>Геометрический отсев смерженных линий: short → sharedSmall, по итоговой длине и по
    /// комнате/элементу доминанты (самый длинный исходный сегмент линии).</summary>
    public static GeometricResult ApplyGeometricFilter(
        IReadOnlyList<RoomLine> mergedLines,
        IReadOnlyCollection<ElementId> insulationElementIds,
        ILogger? logger = null)
    {
        if (mergedLines.Count == 0)
        {
            return new GeometricResult([], 0, 0);
        }

        var insulation = insulationElementIds as HashSet<ElementId> ?? [.. insulationElementIds];
        Dictionary<ElementId, List<RoomLine>> byBoundaryElement = BuildBoundaryElementIndex(mergedLines);

        var final = new List<RoomLine>(mergedLines.Count);
        int filteredShort = 0, filteredSharedSmall = 0;

        foreach (RoomLine line in mergedLines)
        {
            // Утеплитель прошёл категориальный отсев как исключение — на short/sharedSmall это
            // исключение распространяется тоже (Docs/AutoDimension.md, шаг 9.3).
            if (line.Segments.Any(segment => insulation.Contains(segment.BoundaryElementId)))
            {
                final.Add(line);
                continue;
            }

            if (line.AlongMax - line.AlongMin < _minMergedBoundaryLength)
            {
                filteredShort++;
                continue;
            }

            if (UnitManager.FootSqToMeterSq(line.Dominant.Room.Area) < DimensionThresholds.SmallRoomAreaM2
                && TryFindLosingOppositeSide(byBoundaryElement, line) is not null)
            {
                filteredSharedSmall++;
                continue;
            }

            final.Add(line);
        }

        return new GeometricResult(final, filteredShort, filteredSharedSmall);
    }

    // Индекс по ВСЕМ элементам линии, а не только по доминанте: после merge линия покрывает несколько
    // стен, и пара «та же стена с другой стороны» по одной доминанте не находится (доминанта соседа —
    // почти всегда другой элемент).
    private static Dictionary<ElementId, List<RoomLine>> BuildBoundaryElementIndex(IReadOnlyList<RoomLine> lines)
    {
        var index = new Dictionary<ElementId, List<RoomLine>>();

        foreach (RoomLine line in lines)
        {
            foreach (BoundarySegmentRef segment in line.Segments)
            {
                if (segment.BoundaryElementId == ElementId.InvalidElementId)
                {
                    continue;
                }

                if (!index.TryGetValue(segment.BoundaryElementId, out List<RoomLine>? bucket))
                {
                    bucket = [];
                    index[segment.BoundaryElementId] = bucket;
                }

                if (bucket.Count == 0 || !ReferenceEquals(bucket[^1], line))
                {
                    bucket.Add(line);
                }
            }
        }

        return index;
    }

    // Отсеянные грани уже сыграли роль моста внутри merge; из итоговой линии они уходят,
    // along-пределы и доминанта пересчитываются по выжившим — в базисе линии (Direction общий).
    private static RoomLine RebuildFromSurvivors(RoomLine line, List<BoundarySegmentRef> survivors)
    {
        double alongMin = double.PositiveInfinity;
        double alongMax = double.NegativeInfinity;
        double dominantLength = -1;
        BoundarySegmentRef dominant = survivors[0];

        foreach (BoundarySegmentRef segment in survivors)
        {
            double alongStart = segment.Segment.GetEndPoint(0).DotProduct(line.Direction);
            double alongEnd = segment.Segment.GetEndPoint(1).DotProduct(line.Direction);

            alongMin = Math.Min(alongMin, Math.Min(alongStart, alongEnd));
            alongMax = Math.Max(alongMax, Math.Max(alongStart, alongEnd));

            double length = Math.Abs(alongEnd - alongStart);

            if (length > dominantLength)
            {
                dominantLength = length;
                dominant = segment;
            }
        }

        IReadOnlyList<Room> rooms =
        [
            .. survivors
                .Select(static segment => segment.Room)
                .GroupBy(static room => room.Id)
                .Select(static grouped => grouped.First())
                .OrderBy(room => room.Id == dominant.Room.Id ? 0 : 1),
        ];

        return line with
        {
            AlongMin = alongMin,
            AlongMax = alongMax,
            Segments = survivors,
            Rooms = rooms,
            Dominant = dominant,
        };
    }

    // Категориальный отсев по элементу сегмента: раздел/колонна → витраж/скрыт/тонк/врем для стен.
    private static CategoryRejection GetCategoryRejection(Element? element, View view)
    {
        if (element is null)
        {
            return CategoryRejection.None;
        }

        ElementId? categoryId = element.Category?.Id;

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

    /// <summary>Линия той же стены с <b>противоположной</b> стороны (встречные нормали), другого
    /// помещения, совпадающей длины — и только если текущая линия уступает ей по правилу «остаётся одна».
    /// Без правила уступки обе стороны находили друг друга в неизменяемом индексе и обе удалялись:
    /// стена между двумя малыми помещениями исчезала целиком.</summary>
    private static RoomLine? TryFindLosingOppositeSide(
        Dictionary<ElementId, List<RoomLine>> byBoundaryElement,
        RoomLine line)
    {
        double length = line.AlongMax - line.AlongMin;

        foreach (BoundarySegmentRef segment in line.Segments)
        {
            if (!byBoundaryElement.TryGetValue(segment.BoundaryElementId, out List<RoomLine>? siblings))
            {
                continue;
            }

            foreach (RoomLine sibling in siblings)
            {
                if (ReferenceEquals(sibling, line))
                {
                    continue;
                }

                // Встречные нормали — обязательное условие: две линии на ОДНОЙ стороне длинной стены
                // в разных помещениях со случайно совпавшими длинами дублем друг друга не являются.
                if (sibling.InwardNormal.DotProduct(line.InwardNormal) >= 0)
                {
                    continue;
                }

                if (sibling.Dominant.Room.Id == line.Dominant.Room.Id)
                {
                    continue;
                }

                if (Math.Abs((sibling.AlongMax - sibling.AlongMin) - length) > _sharedLengthTolerance)
                {
                    continue;
                }

                if (LosesTo(line, sibling))
                {
                    return sibling;
                }
            }
        }

        return null;
    }

    /// <summary>Из пары дублей остаётся ровно один: большее помещение, при равных площадях (типовые
    /// комнаты — обычное дело) — меньший UniqueId. Сравнение по UniqueId, а не по ElementId: числовой
    /// доступ к Id различается между Revit 2019/2024+, строка стабильна во всех версиях.</summary>
    private static bool LosesTo(RoomLine line, RoomLine sibling)
    {
        double lineArea = line.Dominant.Room.Area;
        double siblingArea = sibling.Dominant.Room.Area;

        return Math.Abs(siblingArea - lineArea) > 1e-9
            ? siblingArea > lineArea
            : string.CompareOrdinal(sibling.Dominant.Room.UniqueId, line.Dominant.Room.UniqueId) < 0;
    }
}
