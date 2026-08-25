using Autodesk.Revit.DB;

namespace AutoDimensionModule.Core;

/// <summary>Типы линейных размеров, выбранные пользователем отдельно для горизонтали и вертикали.</summary>
public sealed record PlanDimensionOptions(DimensionType HorizontalDimensionType, DimensionType VerticalDimensionType)
{
    // При Project North ось X плана — горизонталь чертежа; диагональ 45° относится к горизонтали.
    // Правило H/V — то же, что в DimensionPlacer.Plan (группа размещения).
    public DimensionType ForDirection(XYZ direction)
        => Math.Abs(direction.X) >= Math.Abs(direction.Y) ? HorizontalDimensionType : VerticalDimensionType;
}
