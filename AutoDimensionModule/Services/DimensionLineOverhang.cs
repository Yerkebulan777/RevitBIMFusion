using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

// Вынос концов периметральной размерной линии за свидетели.
// Вызов — DimensionPlacement при сборке запроса периметра. Чистая геометрия — net8-тесты (stub XYZ).
internal static class DimensionLineOverhang
{
    internal static (XYZ Start, XYZ End) Extend(XYZ start, XYZ end, double overhang)
    {
        XYZ delta = end - start;
        if (delta.IsZeroLength())
        {
            return (start, end);
        }

        XYZ direction = delta.Normalize();
        XYZ startOverhang = direction * overhang;
        XYZ extendedStart = start - startOverhang;
        XYZ extendedEnd = end + startOverhang;
        return (extendedStart, extendedEnd);
    }
}
