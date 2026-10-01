using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PerimeterContourOffset
{
    // Знак «наружу» уже на линии: отступ, штрих и текст его не пересчитывают.
    internal static IReadOnlyList<DimLine> Apply(IReadOnlyList<DimLine> contourLines)
    {
        if (contourLines is null || contourLines.Count == 0)
        {
            return [];
        }

        double offsetDistance = UnitManager.MmToFoot(DimensionThresholds.PerimeterOffsetMm);
        var result = new List<DimLine>(contourLines.Count);

        foreach (DimLine source in contourLines)
        {
            Line geometry = source.RequireGeometry();
            XYZ shift = source.ShiftNormal * offsetDistance;
            result.Add(OnLine(source, Line.CreateBound(geometry.GetEndPoint(0) + shift, geometry.GetEndPoint(1) + shift)));
        }

        return result;
    }

    // Id снят с грани до отступа. Нормаль сдвига остаётся наружу.
    private static DimLine OnLine(DimLine source, Line line)
    {
        RoomLineCornerJoin.AxisSpan span = RoomLineCornerJoin.Of(
            line.GetEndPoint(0),
            line.GetEndPoint(1),
            source.Direction,
            source.ShiftNormal);
        return source with
        {
            AlongMin = span.AlongMin,
            AlongMax = span.AlongMax,
            PerpOffset = span.PerpOffset,
            Geometry = line,
        };
    }
}
