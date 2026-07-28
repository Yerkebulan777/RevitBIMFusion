using AutoDimensionModule.Models;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

public static class RoomOffsetLineMerger
{
    private const double CollinearGapMm = 200.0;
    private const double ParallelMergeMaxMm = 500.0;

    private static readonly double _collinearGap = UnitManager.MmToFoot(CollinearGapMm);
    private static readonly double _parallelMergeMax = UnitManager.MmToFoot(ParallelMergeMaxMm);
    private const double PerpendicularTolerance = 1e-6;

    public static List<RoomMergedOffsetLine> Merge(IReadOnlyList<RoomOffsetLineCandidate> candidates, ILogger? logger = null)
    {
        if (candidates.Count == 0)
        {
            return [];
        }

        Dictionary<ElementId, List<(Room Room, Line Segment)>> elementBoundaries = BuildElementBoundaryMap(candidates);
        var parent = new int[candidates.Count];
        for (int idx = 0; idx < parent.Length; idx++)
        {
            parent[idx] = idx;
        }

        for (int left = 0; left < candidates.Count; left++)
        {
            for (int right = left + 1; right < candidates.Count; right++)
            {
                if (CanMerge(candidates[left], candidates[right], elementBoundaries))
                {
                    Union(parent, left, right);
                }
            }
        }

        var groups = new Dictionary<int, List<RoomOffsetLineCandidate>>();

        for (int idx = 0; idx < candidates.Count; idx++)
        {
            int root = Find(parent, idx);
            if (!groups.TryGetValue(root, out List<RoomOffsetLineCandidate>? group))
            {
                group = [];
                groups[root] = group;
            }

            group.Add(candidates[idx]);
        }

        var merged = new List<RoomMergedOffsetLine>(groups.Count);

        foreach (List<RoomOffsetLineCandidate> group in groups.Values)
        {
            merged.Add(BuildMergedLine(group));
        }

        logger?.LogInformation(
            "Room offset lines merged: {CandidateCount} → {MergedCount}",
            candidates.Count,
            merged.Count);

        return merged;
    }


    private static bool CanMerge(
        RoomOffsetLineCandidate left,
        RoomOffsetLineCandidate right,
        Dictionary<ElementId, List<(Room Room, Line Segment)>> elementBoundaries)
    {
        if (!VectorHelper.IsParallel(left.Direction, right.Direction))
        {
            return false;
        }

        if (left.InwardNormal.DotProduct(right.InwardNormal) <= 0)
        {
            return false;
        }

        double perpDelta = Math.Abs(left.PerpOffset - right.PerpOffset);

        if (perpDelta > _parallelMergeMax)
        {
            return false;
        }

        if (!AlongConnected(left.AlongMin, left.AlongMax, right.AlongMin, right.AlongMax))
        {
            return false;
        }

        if (left.Room.Id != right.Room.Id &&
            !RoomsAdjacentViaPerpendicularPartition(left.Room, right.Room, left.Direction, elementBoundaries))
        {
            return false;
        }

        return true;
    }


    private static bool AlongConnected(double alongMinA, double alongMaxA, double alongMinB, double alongMaxB)
    {
        if (alongMaxA < alongMinB)
        {
            return alongMinB - alongMaxA <= _collinearGap;
        }

        if (alongMaxB < alongMinA)
        {
            return alongMinA - alongMaxB <= _collinearGap;
        }

        return true;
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


    private static RoomMergedOffsetLine BuildMergedLine(List<RoomOffsetLineCandidate> group)
    {
        RoomOffsetLineCandidate first = group[0];
        double alongMin = group.Min(c => c.AlongMin);
        double alongMax = group.Max(c => c.AlongMax);
        double mergedPerpOffset = group.Max(c => c.PerpOffset);

        var segments = new List<BoundarySegmentRef>(group.Count);
        var roomIds = new HashSet<ElementId>();
        var rooms = new List<Room>();

        foreach (RoomOffsetLineCandidate candidate in group)
        {
            segments.Add(candidate.Segment);

            if (roomIds.Add(candidate.Room.Id))
            {
                rooms.Add(candidate.Room);
            }
        }

        return new RoomMergedOffsetLine(
            first.Direction,
            first.InwardNormal,
            mergedPerpOffset,
            alongMin,
            alongMax,
            segments,
            rooms);
    }


    private static int Find(int[] parent, int index)
    {
        while (parent[index] != index)
        {
            parent[index] = parent[parent[index]];
            index = parent[index];
        }

        return index;
    }


    private static void Union(int[] parent, int left, int right)
    {
        int rootLeft = Find(parent, left);
        int rootRight = Find(parent, right);

        if (rootLeft != rootRight)
        {
            parent[rootRight] = rootLeft;
        }
    }
}
