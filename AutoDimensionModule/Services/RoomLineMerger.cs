using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace AutoDimensionModule.Services;

/// <summary>Единственный merge finish-границ помещений (до offset).</summary>
public static class RoomLineMerger
{
    public static List<MergedLineGroup<RoomBoundarySegment>> MergeFinishBoundaries(IReadOnlyList<RoomBoundarySegment> segments, ILogger? logger = null)
    {
        if (segments.Count == 0)
        {
            return [];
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

        return ParallelLineMerger.Merge(
            mergeable,
            DimensionThresholds.FinishBoundaryMergeMm,
            DimensionThresholds.FinishBoundaryMergeGapMm,
            static (left, right) => left.Payload.Room.Id == right.Payload.Room.Id);
    }
}
