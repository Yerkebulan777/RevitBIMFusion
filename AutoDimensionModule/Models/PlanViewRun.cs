using Autodesk.Revit.DB;

namespace AutoDimensionModule.Models;

// Параметры вида на прогон: секущая, типы H/V из AutoDimensionAlgorithm.xml, ShortCurveTolerance документа.
// Строятся один раз в PlanDimensionCoordinator.Execute и передаются значением.
internal sealed record PlanViewRun(double CutZ, DimensionType HorizontalType, DimensionType VerticalType, double ShortCurveTolerance)
{
    // Ближе к X — горизонтальный тип, ближе к Y — вертикальный; диагональ — горизонтальный.
    internal DimensionType TypeFor(XYZ direction) => IsHorizontal(direction) ? HorizontalType : VerticalType;

    internal static bool IsHorizontal(XYZ direction) => Math.Abs(direction.X) >= Math.Abs(direction.Y);

    // Ось линии на секущей. Короче ShortCurveTolerance — null.
    internal Line? ToLine(DimLine line) => line.TryToLine(CutZ, ShortCurveTolerance);
}
