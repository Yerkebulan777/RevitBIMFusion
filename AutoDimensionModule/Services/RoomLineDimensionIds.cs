using GeometryUtils;

namespace AutoDimensionModule.Services;

// Стадия 07, после cull: уникальные Id для последующего размера — BoundId ∪ стены,
// чья ось строго перпендикулярно пересекает финальную линию (включая концы), ∪ BoundId
// исходных finish-сегментов, стыкующихся с концом текущего и перпендикулярных ему.
// Чистая геометрия без Revit API — файл линкуется в net8-тесты.
internal static class RoomLineDimensionIds
{
    private const double ParallelEpsilon = 1e-9;

    // 0.5 мм: IFC-петля считает такой зазор уже соединённым и не схлопывает концы в одну точку.
    private const double EndpointJoin = 0.5 / 304.8;

    internal readonly record struct WallAxis(TopologyPoint Start, TopologyPoint Direction, double Length, long Id);

    internal readonly record struct BoundSegment(TopologyPoint Start, TopologyPoint End, long Id);

    internal static IReadOnlyList<long> Collect(
        RoomLineCornerJoin.AxisSpan line,
        IReadOnlyList<WallAxis> walls,
        IReadOnlyList<BoundSegment> ownSegments,
        IReadOnlyList<BoundSegment> neighbors)
    {
        var ids = new SortedSet<long>();
        foreach (BoundSegment own in ownSegments)
        {
            if (own.Id != 0)
            {
                _ = ids.Add(own.Id);
            }
        }

        TopologyPoint origin = RoomLineCornerJoin.PointAt(line, line.AlongMin);
        double length = line.AlongMax - line.AlongMin;

        foreach (WallAxis wall in walls)
        {
            if (Crosses(line.Direction, origin, length, wall))
            {
                _ = ids.Add(wall.Id);
            }
        }

        AddPerpendicularEndIds(ownSegments, neighbors, ids);
        return [.. ids];
    }

    // Inclusive [0, length]: концевые стены — тоже Id для размера. «Строго перпендикулярна» — тот же
    // VectorHelper.IsPerpendicular (1e-9), что у дотяга/hole. Попадание — отрезок оси, не бесконечная прямая.
    private static bool Crosses(TopologyPoint lineDirection, TopologyPoint origin, double length, WallAxis wall)
    {
        if (!SegmentMergePredicate.ArePerpendicular(lineDirection, wall.Direction))
        {
            return false;
        }

        double denominator = lineDirection.Cross(wall.Direction);
        if (Math.Abs(denominator) <= ParallelEpsilon)
        {
            return false;
        }

        TopologyPoint delta = wall.Start - origin;
        double distance = delta.Cross(wall.Direction) / denominator;
        double alongWall = delta.Cross(lineDirection) / denominator;

        return distance >= -ParallelEpsilon
            && distance <= length + ParallelEpsilon
            && alongWall >= -ParallelEpsilon
            && alongWall <= wall.Length + ParallelEpsilon;
    }

    // Стык исходных finish (до offset): ось поперечной стены после inward-сдвига часто лежит
    // за AlongMin/AlongMax и не проходит Crosses — BoundId угла всё равно нужен для размера.
    // Конец своего сегмента: общая вершина (Г) или точка на теле соседа (T в сквозную стену).
    private static void AddPerpendicularEndIds(
        IReadOnlyList<BoundSegment> ownSegments,
        IReadOnlyList<BoundSegment> neighbors,
        SortedSet<long> ids)
    {
        foreach (BoundSegment own in ownSegments)
        {
            foreach (BoundSegment neighbor in neighbors)
            {
                if (neighbor.Id == 0 || !IsPerpendicularNeighbor(own, neighbor))
                {
                    continue;
                }

                _ = ids.Add(neighbor.Id);
            }
        }
    }

    private static bool IsPerpendicularNeighbor(BoundSegment own, BoundSegment neighbor)
    {
        TopologyPoint ownDelta = own.End - own.Start;
        TopologyPoint neighborDelta = neighbor.End - neighbor.Start;
        return !ownDelta.IsZeroLength()
            && !neighborDelta.IsZeroLength()
            && SegmentMergePredicate.ArePerpendicular(ownDelta.Normalize(), neighborDelta.Normalize())
            && EndTouches(own, neighbor);
    }

    private static bool EndTouches(BoundSegment own, BoundSegment neighbor) =>
        PointOnSegment(own.Start, neighbor) || PointOnSegment(own.End, neighbor);

    private static bool PointOnSegment(TopologyPoint point, BoundSegment segment)
    {
        TopologyPoint delta = segment.End - segment.Start;
        double length = delta.Length;
        if (length <= EndpointJoin)
        {
            return false;
        }

        TopologyPoint direction = delta / length;
        TopologyPoint offset = point - segment.Start;
        double along = offset.Dot(direction);
        return Math.Abs(offset.Cross(direction)) <= EndpointJoin
            && along >= -EndpointJoin
            && along <= length + EndpointJoin;
    }
}
