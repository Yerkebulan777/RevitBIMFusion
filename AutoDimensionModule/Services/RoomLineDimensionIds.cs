using GeometryUtils;

namespace AutoDimensionModule.Services;

// Стадия 07, после cull: уникальные Id для последующего размера — BoundId ∪ стены,
// чья ось строго перпендикулярно пересекает финальную линию (включая концы).
// Чистая геометрия без Revit API — файл линкуется в net8-тесты.
internal static class RoomLineDimensionIds
{
    private const double ParallelEpsilon = 1e-9;

    internal readonly record struct WallAxis(TopologyPoint Start, TopologyPoint Direction, double Length, long Id);

    internal static IReadOnlyList<long> Collect(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<long> boundIds, IReadOnlyList<WallAxis> walls)
    {
        var ids = new SortedSet<long>();
        foreach (long boundId in boundIds)
        {
            _ = ids.Add(boundId);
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
}
