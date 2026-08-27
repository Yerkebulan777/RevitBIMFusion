using GeometryUtils;

namespace AutoDimensionModule.Services;

// Стадия 07, после cull: уникальные Id — BoundId ∪ перпендикулярные finish-стыки на концах
// (старый сбор границ) ∪ строго перпендикулярные стены и колонны, чей bbox пересекает
// временный Outline-прямоугольник вокруг линии (замена поиска пересечения оси стены с отрезком).
// Чистая геометрия без Revit API — файл линкуется в net8-тесты.
internal static class RoomLineDimensionIds
{
    // 0.5 мм: IFC-петля считает такой зазор уже соединённым и не схлопывает концы в одну точку.
    private const double EndpointJoin = 0.5 / 304.8;

    internal readonly record struct BoundSegment(TopologyPoint Start, TopologyPoint End, long Id);

    internal static IReadOnlyList<long> Collect(
        RoomLineCornerJoin.AxisSpan line,
        IReadOnlyList<DimensionIdSearchHost> hosts,
        IReadOnlyList<BoundSegment> ownSegments,
        IReadOnlyList<BoundSegment> neighbors,
        double pad)
    {
        var ids = new SortedSet<long>();
        foreach (BoundSegment own in ownSegments)
        {
            if (own.Id != 0)
            {
                _ = ids.Add(own.Id);
            }
        }

        if (hosts.Count > 0)
        {
            DimensionTextSearchArea area = DimensionTextSearchArea.FromLine(
                RoomLineCornerJoin.PointAt(line, line.AlongMin),
                RoomLineCornerJoin.PointAt(line, line.AlongMax),
                pad,
                pad);
            foreach (DimensionIdSearchHost host in hosts)
            {
                if (host.Hits(area, line.Direction))
                {
                    _ = ids.Add(host.Id);
                }
            }
        }

        AddPerpendicularEndIds(ownSegments, neighbors, ids);
        return [.. ids];
    }

    // Стык исходных finish (до offset): ось поперечной стены после inward-сдвига часто лежит
    // за AlongMin/AlongMax и не проходит Outline — BoundId угла всё равно нужен для размера.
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
