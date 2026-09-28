using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PerimeterContourOffset
{
    // Сторона отступа — против Perpendicular контура 01 (внутрь здания, знак от PerimeterEdgeOuterFace):
    // одно решение «наружу» на грань, отступ, штрих снимка и сдвиг текста.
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
            XYZ shift = source.Perpendicular.Negate() * offsetDistance;
            result.Add(OnLine(source, Line.CreateBound(geometry.GetEndPoint(0) + shift, geometry.GetEndPoint(1) + shift)));
        }

        return result;
    }

    // Ось DimLine после отступа — та же прямая, что Geometry. Id уже снят с грани до отступа.
    // Базис источника сохраняется: сдвиг поперечный, Perpendicular по-прежнему внутрь здания.
    private static DimLine OnLine(DimLine source, Line line)
    {
        XYZ start = line.GetEndPoint(0);
        return source with
        {
            AlongMin = start.DotProduct(source.Direction),
            AlongMax = line.GetEndPoint(1).DotProduct(source.Direction),
            PerpOffset = start.DotProduct(source.Perpendicular),
            Geometry = line,
        };
    }
}
