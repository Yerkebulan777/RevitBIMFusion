using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace AutoDimensionModule.Services;

/// <summary>Единственный merge finish-границ помещений (до offset): общий, сквозь комнаты.</summary>
public static class RoomLineMerger
{
    public static List<MergedLineGroup<RoomBoundarySegment>> MergeFinishBoundaries(
        IReadOnlyList<RoomBoundarySegment> segments,
        View view,
        ILogger? logger = null)
    {
        if (segments.Count == 0)
        {
            return [];
        }

        // Правило «скрытых на виде»: сегмент, чей элемент невидим на текущем виде, не участвует
        // в merge — остаётся отдельной линией. Иначе скрытая стена вплотную к видимой склеилась бы
        // с ней в одну линию и утащила бы её в отсев «скрыт» (или нарисовала бы невидимую часть).
        var hiddenCache = new Dictionary<ElementId, bool>();

        bool IsHiddenOnView(ElementId elementId)
        {
            if (elementId == ElementId.InvalidElementId)
            {
                return false;
            }

            if (!hiddenCache.TryGetValue(elementId, out bool hidden))
            {
                hidden = view.Document.GetElement(elementId)?.IsHidden(view) == true;
                hiddenCache[elementId] = hidden;
            }

            return hidden;
        }

        var mergeable = segments
            .Select(segment =>
            {
                XYZ inwardNormal = GeometryHelper.ResolveRoomSideNormal(
                    segment.Segment,
                    segment.Room,
                    logger,
                    DimensionThresholds.RoomInteriorStepMm,
                    DimensionThresholds.RoomPolygonProbeMm);

                return ParallelLineMerger.CreateSegment(segment.Segment, inwardNormal, segment);
            })
            .ToList();

        // Без ограничения на комнату: коллинеарные грани одной стены соседних помещений
        // (коридор, общая стена) склеиваются в одну сквозную линию ещё до фильтра.
        // Guard на сонаправленность Perpendicular (CanMerge) разводит противоположные стороны;
        // canMergeExtra — не склеивать сегменты скрытых элементов (каждый остаётся своим
        // singleton-ом и уходит в фильтр 6.7 на отсев «скрыт»).
        List<MergedLineGroup<RoomBoundarySegment>> groups = ParallelLineMerger.Merge(
            mergeable,
            DimensionThresholds.FinishBoundaryMergeMm,
            DimensionThresholds.FinishBoundaryMergeGapMm,
            canMergeExtra: (left, right) =>
                !IsHiddenOnView(left.Payload.BoundaryElementId)
                && !IsHiddenOnView(right.Payload.BoundaryElementId));

        int hiddenCount = segments.Count(s => IsHiddenOnView(s.BoundaryElementId));

        logger?.LogDebug("merge: скрытых на виде не мержу {HiddenCount} сегментов", hiddenCount);

        return groups;
    }
}
