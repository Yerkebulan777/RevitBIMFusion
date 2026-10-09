using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

// Вынос концов размерной линии за свидетели.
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
        return (start - startOverhang, end + startOverhang);
    }
}
