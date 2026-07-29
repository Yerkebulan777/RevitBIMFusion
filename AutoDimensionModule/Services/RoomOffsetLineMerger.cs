using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace AutoDimensionModule.Services;

public static class RoomOffsetLineMerger
{
    private const double CollinearGapMm = 200.0;
    private const double ParallelMergeMaxMm = 500.0;
    private const double PerpendicularTolerance = 1e-6;

    public static List<RoomMergedOffsetLine> Merge(IReadOnlyList<RoomOffsetLineCandidate> candidates, ILogger? logger = null)
    {
        if (candidates.Count == 0)
        {
            return [];
        }

        Dictionary<ElementId, List<(Room Room, Line Segment)>> elementBoundaries = BuildElementBoundaryMap(candidates);

        List<MergeableLineSegment<RoomOffsetLineCandidate>> mergeable = candidates
            .Select(candidate => ParallelLineMerger.CreateSegment(
                candidate.Segment.Segment,
                candidate.InwardNormal,
                candidate))
            .ToList();

        List<MergedLineGroup<RoomOffsetLineCandidate>> groups = ParallelLineMerger.Merge(
            mergeable,
            ParallelMergeMaxMm,
            CollinearGapMm,
            MergedLinePosition.MaxSide,
            (left, right) => CanMergeExtra(left.Payload, right.Payload, elementBoundaries));

        var merged = new List<RoomMergedOffsetLine>(groups.Count);

        foreach (MergedLineGroup<RoomOffsetLineCandidate> group in groups)
        {
            merged.Add(BuildMergedLine(group));
        }

        logger?.LogInformation("Шаг 2d-pre: merge {CandidateCount} → {MergedCount} цепочек", candidates.Count, merged.Count);

        return merged;
    }


    private static bool CanMergeExtra(
        RoomOffsetLineCandidate left,
        RoomOffsetLineCandidate right,
        Dictionary<ElementId, List<(Room Room, Line Segment)>> elementBoundaries)
    {
        if (left.InwardNormal.DotProduct(right.InwardNormal) <= 0)
        {
            return false;
        }

        return left.Room.Id == right.Room.Id ||
            RoomsAdjacentViaPerpendicularPartition(left.Room, right.Room, left.Direction, elementBoundaries);
    }


    private static bool RoomsAdjacentViaPerpendicularPartition(
        Room roomA,
        Room roomB,
        XYZ lineDirection,
        Dictionary<ElementId, List<(Room Room, Line Segment)>> elementBoundaries)
    {
        foreach (KeyValuePair<ElementId, List<(Room Room, Line Segment)>> entry in elementBoundaries)
        {
            if (entry.Key == ElementId.InvalidElementId)
            {
                continue;
            }

            bool hasRoomA = false;
            bool hasRoomB = false;
            Line? partitionSegment = null;

            foreach ((Room Room, Line Segment) item in entry.Value)
            {
                if (item.Room.Id == roomA.Id)
                {
                    hasRoomA = true;
                    partitionSegment ??= item.Segment;
                }

                if (item.Room.Id == roomB.Id)
                {
                    hasRoomB = true;
                    partitionSegment ??= item.Segment;
                }
            }

            if (!hasRoomA || !hasRoomB || partitionSegment is null)
            {
                continue;
            }

            XYZ partitionDelta = partitionSegment.GetEndPoint(1) - partitionSegment.GetEndPoint(0);

            if (partitionDelta.GetLength() < 1e-9)
            {
                continue;
            }

            XYZ partitionDirection = partitionDelta.Normalize();

            if (VectorHelper.IsPerpendicular(partitionDirection, lineDirection, PerpendicularTolerance))
            {
                return true;
            }
        }

        return false;
    }


    private static Dictionary<ElementId, List<(Room Room, Line Segment)>> BuildElementBoundaryMap(
        IReadOnlyList<RoomOffsetLineCandidate> candidates)
    {
        var map = new Dictionary<ElementId, List<(Room Room, Line Segment)>>();

        foreach (RoomOffsetLineCandidate candidate in candidates)
        {
            ElementId elementId = candidate.Segment.BoundaryElementId;

            if (!map.TryGetValue(elementId, out List<(Room Room, Line Segment)>? entries))
            {
                entries = [];
                map[elementId] = entries;
            }

            entries.Add((candidate.Room, candidate.Segment.Segment));
        }

        return map;
    }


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
