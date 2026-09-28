using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PerimeterContourOffset
{
    // Сторона отступа — OutwardNormal контура 01 (PerimeterEdgeOuterFace): одно решение «наружу»
    // на грань, отступ и штрих снимка.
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
            XYZ shift = source.OutwardNormal * offsetDistance;
            result.Add(OnLine(source, Line.CreateBound(geometry.GetEndPoint(0) + shift, geometry.GetEndPoint(1) + shift)));
        }

        return result;
    }

    // Ось DimLine после отступа — та же прямая, что Geometry. Id уже снят с грани до отступа.
    private static DimLine OnLine(DimLine source, Line line)
    {
        XYZ start = line.GetEndPoint(0);
        XYZ direction = line.Direction;
        XYZ perpendicular = XYZ.BasisZ.CrossProduct(direction);
        return source with
        {
            Direction = direction,
            Perpendicular = perpendicular,
            AlongMin = start.DotProduct(direction),
            AlongMax = line.GetEndPoint(1).DotProduct(direction),
            PerpOffset = start.DotProduct(perpendicular),
            Geometry = line,
        };
    }
}
