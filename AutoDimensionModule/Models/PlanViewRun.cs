using Autodesk.Revit.DB;

namespace AutoDimensionModule.Models;

internal sealed record PlanViewRun(double CutZ, DimensionType HorizontalType, DimensionType VerticalType, double ShortCurveTolerance)
{
    internal DimensionType TypeFor(XYZ direction) => IsHorizontal(direction) ? HorizontalType : VerticalType;

    internal static bool IsHorizontal(XYZ direction) => Math.Abs(direction.X) >= Math.Abs(direction.Y);

    internal Line? ToLine(DimLine line) => line.TryToLine(CutZ, ShortCurveTolerance);
}
