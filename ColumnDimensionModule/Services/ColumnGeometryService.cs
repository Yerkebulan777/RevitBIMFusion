using Autodesk.Revit.DB;
using RevitUtils.Helpers;

namespace ColumnDimensionModule.Services;

/// <summary>Геометрия колонны: габариты профиля из swept profile.</summary>
internal static class ColumnGeometryService
{
    /// <summary>Габариты сечения колонны из swept profile: (вдоль X семейства, вдоль Y семейства) в футах.</summary>
    public static (double SizeX, double SizeY) GetProfileSize(FamilyInstance column)
        => DimensionHelper.GetColumnProfileSize(column);
}

