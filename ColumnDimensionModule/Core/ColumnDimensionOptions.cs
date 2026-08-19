using Autodesk.Revit.DB;

namespace ColumnDimensionModule.Core;

/// <summary>Параметры образмеривания, выбранные пользователем в диалоге.</summary>
public sealed record ColumnDimensionOptions(
    DimensionType DimensionType,
    bool DimensionVisibleInView,
    bool FirstRowEnabled,
    double FirstRowIndentMm,
    bool SecondRowEnabled,
    double SecondRowIndentMm)
{
    /// <summary>Отступ первого ряда размеров во внутренних единицах (футы).</summary>
    public double FirstRowIndentFt => RevitUtils.Helpers.UnitManager.MmToFoot(FirstRowIndentMm);

    /// <summary>Отступ второго ряда размеров во внутренних единицах (футы).</summary>
    public double SecondRowIndentFt => RevitUtils.Helpers.UnitManager.MmToFoot(SecondRowIndentMm);
}
