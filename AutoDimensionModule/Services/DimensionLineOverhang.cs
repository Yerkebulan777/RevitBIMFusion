using GeometryUtils;

namespace AutoDimensionModule.Services;

// Вынос концов размерной линии за свидетели. Чистая геометрия без Revit API — линкуется в net8-тесты.
internal static class DimensionLineOverhang
{
    internal static (TopologyPoint Start, TopologyPoint End) Extend(TopologyPoint start, TopologyPoint end, double overhang)
    {
        TopologyPoint direction = (end - start).Normalize();
        return direction.IsZeroLength()
            ? (start, end)
            : (start - (direction * overhang), end + (direction * overhang));
    }
}
