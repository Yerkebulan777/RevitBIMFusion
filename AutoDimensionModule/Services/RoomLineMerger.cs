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
    public static List<MergedLineGroup<RoomBoundarySegment>> MergeFinishBoundaries(
        IReadOnlyList<RoomBoundarySegment> segments,
        ILogger? logger = null)
    {
        if (segments.Count == 0)
        {
            return [];
        }

        List<MergeableLineSegment<RoomBoundarySegment>> mergeable = segments
            .Select(segment =>
            {
                XYZ inwardNormal = GeometryHelper.ResolveRoomSideNormal(
                    segment.Segment,
                    segment.Room,
                    logger,
                    PlanDimensionThresholds.RoomInteriorStepMm,
                    PlanDimensionThresholds.RoomPolygonProbeMm);

                return ParallelLineMerger.CreateSegment(segment.Segment, inwardNormal, segment);
            })
            .ToList();

        List<MergedLineGroup<RoomBoundarySegment>> groups = ParallelLineMerger.Merge(
            mergeable,
            PlanDimensionThresholds.FinishBoundaryMergeMm,
            PlanDimensionThresholds.FinishBoundaryMergeMm,
            static (left, right) => left.Payload.Room.Id == right.Payload.Room.Id);

        if (groups.Count < segments.Count)
        {
            logger?.LogDebug(
                "Merge finish-границ: {RawCount} → {MergedCount} (порог {ThresholdMm} мм)",
                segments.Count,
                groups.Count,
                PlanDimensionThresholds.FinishBoundaryMergeMm);
        }

        return groups;
    }
}
