using Autodesk.Revit.DB;
using RevitUtils.Models;

namespace RevitUtils.Helpers;

/// <summary>Объединение коллинеарных и почти параллельных (смещённых) линий в плоскости XY.</summary>
public static class ParallelLineMerger
{
    /// <summary>
    /// Строит сегмент в канонической системе: Direction — вдоль оси, Perpendicular — поперёк (знак из hint).
    /// </summary>
    public static MergeableLineSegment<T> CreateSegment<T>(Line segment, XYZ perpendicularHint, T payload)
    {
        if (segment is null)
        {
            throw new ArgumentNullException(nameof(segment));
        }

        if (perpendicularHint is null)
        {
            throw new ArgumentNullException(nameof(perpendicularHint));
        }

        if (payload is null)
        {
            throw new ArgumentNullException(nameof(payload));
        }

        XYZ start = segment.GetEndPoint(0);
        XYZ end = segment.GetEndPoint(1);
        XYZ delta = end - start;

        if (delta.GetLength() < 1e-9)
        {
            throw new ArgumentException("Segment length is zero.", nameof(segment));
        }

        XYZ direction = VectorHelper.CanonicalGridDirection(delta);
        XYZ perpendicular = new XYZ(-direction.Y, direction.X, 0);

        if (perpendicularHint.DotProduct(perpendicular) < 0)
        {
            perpendicular = perpendicular.Negate();
        }

        double alongStart = start.DotProduct(direction);
        double alongEnd = end.DotProduct(direction);
        double alongMin = Math.Min(alongStart, alongEnd);
        double alongMax = Math.Max(alongStart, alongEnd);
        XYZ mid = segment.Evaluate(0.5, true);
        double perpOffset = mid.DotProduct(perpendicular);

        return new MergeableLineSegment<T>(
            segment,
            direction,
            perpendicular,
            alongMin,
            alongMax,
            perpOffset,
            payload);
    }

    /// <summary>
    /// Объединяет параллельные отрезки: Δperp ≤ parallelOffsetThresholdMm, разрыв вдоль оси ≤ collinearGapThresholdMm.
    /// </summary>
    public static List<MergedLineGroup<T>> Merge<T>(
        IReadOnlyList<MergeableLineSegment<T>> segments,
        double parallelOffsetThresholdMm,
        double collinearGapThresholdMm,
        MergedLinePosition position,
        Func<MergeableLineSegment<T>, MergeableLineSegment<T>, bool>? canMergeExtra = null)
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        if (segments.Count == 0)
        {
            return [];
        }

        if (parallelOffsetThresholdMm < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(parallelOffsetThresholdMm));
        }

        if (collinearGapThresholdMm < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(collinearGapThresholdMm));
        }

        double parallelOffsetThreshold = UnitManager.MmToFoot(parallelOffsetThresholdMm);
        double collinearGapThreshold = UnitManager.MmToFoot(collinearGapThresholdMm);

        int[] parent = new int[segments.Count];
        for (int idx = 0; idx < parent.Length; idx++)
        {
            parent[idx] = idx;
        }

        for (int left = 0; left < segments.Count; left++)
        {
            for (int right = left + 1; right < segments.Count; right++)
            {
                if (CanMerge(
                        segments[left],
                        segments[right],
                        parallelOffsetThreshold,
                        collinearGapThreshold,
                        canMergeExtra))
                {
                    Union(parent, left, right);
                }
            }
        }

        var groups = new Dictionary<int, List<MergeableLineSegment<T>>>();

        for (int idx = 0; idx < segments.Count; idx++)
        {
            int root = Find(parent, idx);
            if (!groups.TryGetValue(root, out List<MergeableLineSegment<T>>? group))
            {
                group = [];
                groups[root] = group;
            }

            group.Add(segments[idx]);
        }

        var merged = new List<MergedLineGroup<T>>(groups.Count);

        foreach (List<MergeableLineSegment<T>> group in groups.Values)
        {
            merged.Add(BuildMergedGroup(group, position));
        }

        return merged;
    }

    /// <summary>Строит Line по каноническим координатам (как RoomDimensionService).</summary>
    public static Line BuildSegment(
        XYZ direction,
        XYZ perpendicular,
        double alongMin,
        double alongMax,
        double perpOffset,
        double elevation)
    {
        XYZ start = (direction * alongMin) + (perpendicular * perpOffset) + (XYZ.BasisZ * elevation);
        XYZ end = (direction * alongMax) + (perpendicular * perpOffset) + (XYZ.BasisZ * elevation);

        return start.DistanceTo(end) < 1e-9 ? Line.CreateBound(start, start + direction) : Line.CreateBound(start, end);
    }

    public static double ResolveMergedPerpOffset(IReadOnlyList<double> perpOffsets, MergedLinePosition position)
    {
        if (perpOffsets.Count == 0)
        {
            throw new ArgumentException("At least one offset is required.", nameof(perpOffsets));
        }

        double min = perpOffsets.Min();
        double max = perpOffsets.Max();

        return position switch
        {
            MergedLinePosition.MinSide => min,
            MergedLinePosition.MaxSide => max,
            MergedLinePosition.Middle => (min + max) / 2.0,
            _ => max,
        };
    }


    private static bool CanMerge<T>(
        MergeableLineSegment<T> left,
        MergeableLineSegment<T> right,
        double parallelOffsetThreshold,
        double collinearGapThreshold,
        Func<MergeableLineSegment<T>, MergeableLineSegment<T>, bool>? canMergeExtra)
    {
        if (!VectorHelper.IsParallel(left.Direction, right.Direction))
        {
            return false;
        }

        double perpDelta = Math.Abs(left.PerpOffset - right.PerpOffset);
        if (perpDelta > parallelOffsetThreshold)
        {
            return false;
        }

        if (!AlongConnected(left.AlongMin, left.AlongMax, right.AlongMin, right.AlongMax, collinearGapThreshold))
        {
            return false;
        }

        return canMergeExtra?.Invoke(left, right) ?? true;
    }


    private static bool AlongConnected(
        double alongMinA,
        double alongMaxA,
        double alongMinB,
        double alongMaxB,
        double collinearGapThreshold)
    {
        return alongMaxA < alongMinB
            ? alongMinB - alongMaxA <= collinearGapThreshold
            : alongMaxB >= alongMinA || alongMinA - alongMaxB <= collinearGapThreshold;
    }


    private static MergedLineGroup<T> BuildMergedGroup<T>(List<MergeableLineSegment<T>> group, MergedLinePosition position)
    {
        MergeableLineSegment<T> first = group[0];
        double alongMin = group.Min(item => item.AlongMin);
        double alongMax = group.Max(item => item.AlongMax);
        double mergedPerpOffset = ResolveMergedPerpOffset([.. group.Select(item => item.PerpOffset)], position);
        double elevation = first.Segment.GetEndPoint(0).Z;
        Line mergedSegment = BuildSegment(first.Direction, first.Perpendicular, alongMin, alongMax, mergedPerpOffset, elevation);

        return new MergedLineGroup<T>(
            first.Direction,
            first.Perpendicular,
            mergedPerpOffset,
            alongMin,
            alongMax,
            mergedSegment,
            group.Select(item => item.Payload).ToList());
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
