using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;

namespace AutoDimensionModule.Pipeline;

internal sealed record PlanViewRun(double CutZ, DimensionType HorizontalType, DimensionType VerticalType, double ShortCurveTolerance)
{
    internal DimensionType GetDimensionType(XYZ direction) => IsHorizontal(direction) ? HorizontalType : VerticalType;

    internal static bool IsHorizontal(XYZ direction) => Math.Abs(direction.X) >= Math.Abs(direction.Y);

    internal Line? CreateLine(DimLine line) => line.TryToLine(CutZ, ShortCurveTolerance);
}
