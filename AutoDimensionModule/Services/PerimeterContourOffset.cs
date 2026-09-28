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
            Line working = TryOffsetLine(geometry, SignedDistance(geometry, source.OutwardNormal, offsetDistance)) ?? geometry;
            result.Add(OnLine(source, working, source.OutwardNormal));
        }

        return result;
    }

    // Ось DimLine после отступа — та же прямая, что Geometry. Id уже снят с грани до отступа.
    private static DimLine OnLine(DimLine source, Line line, XYZ outward)
    {
        XYZ start = line.GetEndPoint(0);
        XYZ end = line.GetEndPoint(1);
        XYZ delta = end - start;
        if (delta.IsZeroLength())
        {
            return source with { Geometry = line, OutwardNormal = outward };
        }

        XYZ direction = delta.Normalize();
        XYZ perpendicular = XYZ.BasisZ.CrossProduct(direction);
        if (perpendicular.IsZeroLength())
        {
            return source with { Geometry = line, OutwardNormal = outward };
        }

        perpendicular = perpendicular.Normalize();
        return source with
        {
            Direction = direction,
            Perpendicular = perpendicular,
            AlongMin = start.DotProduct(direction),
            AlongMax = end.DotProduct(direction),
            PerpOffset = start.DotProduct(perpendicular),
            Geometry = line,
            OutwardNormal = outward,
        };
    }

    // CreateOffset(+d, BasisZ) уводит линию вправо (−BasisZ × Direction), наружу слева — отрицательный d.
    private static double SignedDistance(Line line, XYZ outward, double distance)
        => outward.DotProduct(XYZ.BasisZ.CrossProduct(line.Direction)) > 0 ? -distance : distance;

    private static Line? TryOffsetLine(Line line, double signedDistance)
    {
        try
        {
            return line.CreateOffset(signedDistance, XYZ.BasisZ) as Line;
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.InvalidOperationException or Autodesk.Revit.Exceptions.ArgumentException)
        {
            return null;
        }
    }
}
