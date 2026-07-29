using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace AutoDimensionModule.Services;

/// <summary>Единая точка merge линий помещений: finish-границы и offset-цепочки.</summary>
public static class RoomLineMerger
{
    private static readonly RoomSideMergeOptions<RoomBoundarySegment> _boundaryRoomSide = new(
        static segment => segment.Room,
        static segment => segment.RoomCentroid,
        PlanDimensionThresholds.RoomInteriorStepMm,
        PlanDimensionThresholds.RoomPolygonProbeMm);

    private static readonly RoomSideMergeOptions<RoomOffsetLineCandidate> _offsetRoomSide = new(
        static candidate => candidate.Room,
        static candidate => GeometryHelper.CalculateRoomCentroid(candidate.Room),
        PlanDimensionThresholds.RoomInteriorStepMm,
        PlanDimensionThresholds.RoomPolygonProbeMm);

    private static readonly RoomSideMergeOptions<Room> _debugRoomSide = new(
        static room => room,
        static room => GeometryHelper.CalculateRoomCentroid(room),
        PlanDimensionThresholds.RoomInteriorStepMm,
        PlanDimensionThresholds.RoomPolygonProbeMm);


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

        List<MergedLineGroup<RoomBoundarySegment>> groups = ParallelLineMerger.MergeTowardRoomSide(
            mergeable,
            PlanDimensionThresholds.FinishBoundaryMergeMm,
            _boundaryRoomSide,
            static (left, right) => left.Payload.Room.Id == right.Payload.Room.Id,
            logger);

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


    public static List<MergedLineGroup<RoomOffsetLineCandidate>> MergeOffsetLines(
        IReadOnlyList<RoomOffsetLineCandidate> candidates,
        Func<MergeableLineSegment<RoomOffsetLineCandidate>, MergeableLineSegment<RoomOffsetLineCandidate>, bool>? canMergeExtra,
        ILogger? logger = null)
    {
        if (candidates.Count == 0)
        {
            return [];
        }

        List<MergeableLineSegment<RoomOffsetLineCandidate>> mergeable = candidates
            .Select(candidate => ParallelLineMerger.CreateSegment(
                candidate.Segment.Segment,
                candidate.InwardNormal,
                candidate))
            .ToList();

        return ParallelLineMerger.MergeTowardRoomSide(
            mergeable,
            PlanDimensionThresholds.OffsetLineMergeMm,
            _offsetRoomSide,
            canMergeExtra,
            logger);
    }


    public static List<MergedLineGroup<Room>> MergeDebugOffsetLines(
        IReadOnlyList<(Line OffsetLine, Room Room)> offsetLines,
        ILogger? logger = null)
    {
        if (offsetLines.Count == 0)
        {
            return [];
        }

        List<MergeableLineSegment<Room>> mergeable = offsetLines
            .Select(item =>
            {
                XYZ inwardNormal = GeometryHelper.ResolveRoomSideNormal(
                    item.OffsetLine,
                    item.Room,
                    logger,
                    PlanDimensionThresholds.RoomInteriorStepMm,
                    PlanDimensionThresholds.RoomPolygonProbeMm);

                return ParallelLineMerger.CreateSegment(item.OffsetLine, inwardNormal, item.Room);
            })
            .ToList();

        return ParallelLineMerger.MergeTowardRoomSide(
            mergeable,
            PlanDimensionThresholds.FinishBoundaryMergeMm,
            _debugRoomSide,
            static (left, right) => left.Payload.Id == right.Payload.Id,
            logger);
    }
}
