using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Microsoft.Extensions.Logging;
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

        if (delta.IsZeroLength())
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
        return MergeInternal(segments, parallelOffsetThresholdMm, collinearGapThresholdMm, canMergeExtra, null, null, position);
    }


    private static List<MergedLineGroup<T>> MergeInternal<T>(
        IReadOnlyList<MergeableLineSegment<T>> segments,
        double parallelOffsetThresholdMm,
        double collinearGapThresholdMm,
        Func<MergeableLineSegment<T>, MergeableLineSegment<T>, bool>? canMergeExtra,
        RoomSideMergeOptions<T>? roomSide,
        ILogger? logger,
        MergedLinePosition position = MergedLinePosition.MaxSide)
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
            merged.Add(roomSide is null
                ? BuildMergedGroup(group, position)
                : BuildMergedGroupTowardRoomSide(group, roomSide, logger));
        }

        return merged;
    }

    /// <summary>
    /// Объединяет параллельные отрезки с одинаковым порогом Δperp и gap;
    /// объединённая линия строится со стороны помещения (проба IsPointInRoom).
    /// </summary>
    public static List<MergedLineGroup<T>> MergeTowardRoomSide<T>(
        IReadOnlyList<MergeableLineSegment<T>> segments,
        double mergeThresholdMm,
        RoomSideMergeOptions<T> roomSide,
        Func<MergeableLineSegment<T>, MergeableLineSegment<T>, bool>? canMergeExtra = null,
        ILogger? logger = null)
    {
        if (roomSide is null)
        {
            throw new ArgumentNullException(nameof(roomSide));
        }

        return MergeInternal(segments, mergeThresholdMm, mergeThresholdMm, canMergeExtra, roomSide, logger);
    }


    /// <summary>
    /// Finish-линия merge-группы, ближайшая к interior помещения (max mid·inwardNormal).
    /// </summary>
    public static double ResolveInnermostPerpOffset(
        IReadOnlyList<Line> sourceSegments,
        XYZ inwardNormal)
    {
        if (sourceSegments.Count == 0)
        {
            throw new ArgumentException("At least one segment is required.", nameof(sourceSegments));
        }

        double bestInward = double.NegativeInfinity;
        double chosen = sourceSegments[0].Evaluate(0.5, true).DotProduct(inwardNormal);

        foreach (Line segment in sourceSegments)
        {
            XYZ mid = segment.Evaluate(0.5, true);
            double inward = mid.DotProduct(inwardNormal);

            if (inward > bestInward)
            {
                bestInward = inward;
                chosen = inward;
            }
        }

        return chosen;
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

        return start.IsAlmostEqualTo(end) ? Line.CreateBound(start, start + direction) : Line.CreateBound(start, end);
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

        // Perpendicular ориентирован по hint (внутрь помещения / наружу фасада), поэтому у двух
        // противолежащих сторон он противонаправлен, а PerpOffset измерен в разных системах:
        // для сторон на координатах a и b получается |a − (−b)| = |a + b|. Эта величина мала, когда
        // стороны почти симметричны относительно нуля координат, и тогда merge склеивает
        // противоположные стены независимо от реального расстояния между ними (комната 807: стены
        // в 2325 мм друг от друга дали |Δ| ≈ 175 мм и потеряли одну линию грани).
        if (left.Perpendicular.DotProduct(right.Perpendicular) <= 0)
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


    private static MergedLineGroup<T> BuildMergedGroupTowardRoomSide<T>(
        List<MergeableLineSegment<T>> group,
        RoomSideMergeOptions<T> roomSide,
        ILogger? logger)
    {
        MergeableLineSegment<T> first = group[0];
        double alongMin = group.Min(item => item.AlongMin);
        double alongMax = group.Max(item => item.AlongMax);
        double elevation = first.Segment.GetEndPoint(0).Z;
        Room room = roomSide.GetRoom(first.Payload);

        Line rep = BuildSegment(
            first.Direction,
            first.Perpendicular,
            alongMin,
            alongMax,
            (group.Min(item => item.PerpOffset) + group.Max(item => item.PerpOffset)) / 2.0,
            elevation);

        XYZ inwardNormal = GeometryHelper.ResolveRoomSideNormal(
            rep,
            room,
            logger,
            roomSide.RoomInteriorStepMm,
            roomSide.RoomPolygonProbeMm);

        double mergedPerpOffset = ResolveInnermostPerpOffset(
            [.. group.Select(item => item.Segment)],
            inwardNormal);

        Line mergedSegment = BuildSegment(
            first.Direction,
            inwardNormal,
            alongMin,
            alongMax,
            mergedPerpOffset,
            elevation);

        return new MergedLineGroup<T>(
            first.Direction,
            inwardNormal,
            mergedPerpOffset,
            alongMin,
            alongMax,
            mergedSegment,
            group.Select(item => item.Payload).ToList());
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
