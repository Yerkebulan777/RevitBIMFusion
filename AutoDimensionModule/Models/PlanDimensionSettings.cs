using Autodesk.Revit.DB;

namespace AutoDimensionModule.Models;

/// <summary>Контекст прогона Auto Dimension: секущая и типы H/V. Заполняется в Execute после диалога.</summary>
internal static class PlanDimensionSettings
{
    public static double CutZ;

    public static DimensionType HorizontalType = null!;

    public static DimensionType VerticalType = null!;
}
