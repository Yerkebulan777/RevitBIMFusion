using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Те же грани, что уйдут в NewDimension.
internal sealed class DimensionReferenceCounter(View view, PlanLineDimensioner.GeometryCache cache)
{
    // Плотность — по положениям граней вдоль линии, не по их числу.
    internal DimLine Scored(DimLine line)
    {
        if (line.TryToLine(PlanDimensionSettings.CutZ) is not Line geometry)
        {
            return line.WithScore([]);
        }

        XYZ origin = geometry.GetEndPoint(0);
        XYZ direction = geometry.Direction;
        return line.WithScore([.. Faces(line, geometry).Select(face => AlongMm(face.Corners, origin, direction))]);
    }

    internal List<PlanLineDimensioner.PickedFace> Faces(DimLine line)
        => line.TryToLine(PlanDimensionSettings.CutZ) is Line geometry ? Faces(line, geometry) : [];

    // Грань перпендикулярна линии: углы (у Grid — концы оси) на одном месте вдоль неё, берётся среднее.
    private static double AlongMm(XYZ[] corners, XYZ origin, XYZ direction)
        => UnitManager.FootToMm(corners.Average(corner => (corner - origin).DotProduct(direction)));

    private List<PlanLineDimensioner.PickedFace> Faces(DimLine line, Line geometry)
        => PlanLineDimensioner.CollectReferences(view, geometry, RoomLineDimensionIdCollector.CollectBoundElementIds(line), cache);
}
