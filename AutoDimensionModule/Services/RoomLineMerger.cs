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
    public static List<MergedLineGroup<RoomBoundarySegment>> MergeFinishBoundaries(IReadOnlyList<RoomBoundarySegment> segments, ILogger? logger = null)
    {
        if (segments.Count > 0)
        {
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
            // Guard на сонаправленность Perpendicular (CanMerge) разводит противоположные стороны.
            return ParallelLineMerger.Merge(
                mergeable,
                DimensionThresholds.FinishBoundaryMergeMm,
                DimensionThresholds.FinishBoundaryMergeGapMm);
        }

        return [];
    }
}
