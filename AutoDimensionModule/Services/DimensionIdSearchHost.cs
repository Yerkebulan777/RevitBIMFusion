using GeometryUtils;

namespace AutoDimensionModule.Services;

// Кандидат Id размера: bbox элемента и оси стен. Колонна — IsWall = false.
// Hits — AABB tes-linked. На виде пересечение — PlanSectionOutline (нативный Outline на Cut Plane)
// плюс фильтр перпендикуляра. Чистая геометрия без Revit API — линкуется в net8-тесты.
internal readonly record struct DimensionIdSearchHost(
    long Id,
    PlanElementOutline Box,
    IReadOnlyList<TopologyPoint> WallDirections,
    bool IsWall)
{
    internal bool Hits(DimensionTextSearchArea area, TopologyPoint lineDirection)
    {
        if (Id == 0 || !area.Intersects(Box))
        {
            return false;
        }

        if (!IsWall)
        {
            return true;
        }

        TopologyPoint line = lineDirection.Normalize();
        foreach (TopologyPoint wallDirection in WallDirections)
        {
            TopologyPoint wall = wallDirection.Normalize();
            if (!wall.IsZeroLength() && SegmentMergePredicate.ArePerpendicular(line, wall))
            {
                return true;
            }
        }

        return false;
    }
}
