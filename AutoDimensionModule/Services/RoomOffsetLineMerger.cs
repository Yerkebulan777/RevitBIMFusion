using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;

namespace AutoDimensionModule.Services;

public static class RoomOffsetLineMerger
{
    public static List<RoomMergedOffsetLine> Merge(IReadOnlyList<RoomOffsetLineCandidate> candidates, ILogger? logger = null)
    {
        if (candidates.Count == 0)
        {
            return [];
        }

        var merged = new List<RoomMergedOffsetLine>();

        foreach (IGrouping<ElementId, RoomOffsetLineCandidate> roomGroup in candidates.GroupBy(static c => c.Room.Id))
        {
            List<MergedLineGroup<RoomOffsetLineCandidate>> groups = RoomLineMerger.MergeOffsetLines(
                [.. roomGroup],
                CanMergeWithinRoom,
                logger);

            foreach (MergedLineGroup<RoomOffsetLineCandidate> group in groups)
            {
                merged.Add(BuildMergedLine(group));
            }
        }

        logger?.LogInformation("Шаг 2d-pre: merge {CandidateCount} → {MergedCount} цепочек", candidates.Count, merged.Count);

        return merged;
    }


    private static bool CanMergeWithinRoom(
        MergeableLineSegment<RoomOffsetLineCandidate> left,
        MergeableLineSegment<RoomOffsetLineCandidate> right) =>
        left.Payload.Room.Id == right.Payload.Room.Id &&
        left.Payload.InwardNormal.DotProduct(right.Payload.InwardNormal) > 0;


    private static RoomMergedOffsetLine BuildMergedLine(MergedLineGroup<RoomOffsetLineCandidate> group)
    {
        var segments = new List<BoundarySegmentRef>(group.Payloads.Count);
        var roomIds = new HashSet<ElementId>();
        var rooms = new List<Room>();

        foreach (RoomOffsetLineCandidate candidate in group.Payloads)
        {
            segments.Add(candidate.Segment);

            if (roomIds.Add(candidate.Room.Id))
            {
                rooms.Add(candidate.Room);
            }
        }

        return new RoomMergedOffsetLine(
            group.Direction,
            group.Perpendicular,
            group.MergedPerpOffset,
            group.AlongMin,
            group.AlongMax,
            segments,
            rooms);
    }
}
