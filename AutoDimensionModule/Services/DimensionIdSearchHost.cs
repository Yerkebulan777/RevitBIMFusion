using GeometryUtils;

namespace AutoDimensionModule.Services;

// Кандидат Id размера: bbox элемента. Колонна — IsWall = false (ориентация для Outline не важна).
// Hits — AABB tes-linked. На виде пересечение — PlanSectionOutline (нативный Outline на Cut Plane).
// Чистая геометрия без Revit API — линкуется в net8-тесты.
internal readonly record struct DimensionIdSearchHost(
    long Id,
    PlanElementOutline Box,
    IReadOnlyList<TopologyPoint> WallDirections,
    bool IsWall)
{
    private const double PadEpsilon = 1e-9;

    internal bool Hits(DimensionTextSearchArea area) => Id != 0 && area.Intersects(Box);

    // Прямоугольник pad во все стороны от линии. Любой хост, чей bbox пересекает полосу.
    // Уникальные Id — SortedSet.
    internal static IReadOnlyList<long> CollectOutlineIds(
        RoomLineCornerJoin.AxisSpan line,
        IReadOnlyList<DimensionIdSearchHost> hosts,
        double pad)
    {
        if (pad <= PadEpsilon || hosts.Count == 0)
        {
            return [];
        }

        DimensionTextSearchArea area = DimensionTextSearchArea.FromLine(
            RoomLineCornerJoin.PointAt(line, line.AlongMin),
            RoomLineCornerJoin.PointAt(line, line.AlongMax),
            pad,
            pad);
        var ids = new SortedSet<long>();
        foreach (DimensionIdSearchHost host in hosts)
        {
            if (host.Hits(area))
            {
                _ = ids.Add(host.Id);
            }
        }

        return [.. ids];
    }
}
