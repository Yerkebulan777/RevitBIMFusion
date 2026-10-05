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
        List<PlanLineDimensioner.PickedFace> faces = Faces(line, geometry);
        var alongMm = new double[faces.Count];
        for (int i = 0; i < faces.Count; i++)
        {
            alongMm[i] = AlongMm(faces[i].Corners, origin, direction);
        }

        return line.WithScore(alongMm);
    }

    internal List<PlanLineDimensioner.PickedFace> Faces(DimLine line)
        => line.TryToLine(PlanDimensionSettings.CutZ) is Line geometry ? Faces(line, geometry) : [];

    // Грань перпендикулярна линии: углы (у Grid — концы оси) на одном месте вдоль неё, берётся среднее.
    private static double AlongMm(XYZ[] corners, XYZ origin, XYZ direction)
    {
        if (corners.Length == 0)
        {
            throw new InvalidOperationException("Sequence contains no elements");
        }

        double sum = 0;
        for (int i = 0; i < corners.Length; i++)
        {
            sum += (corners[i] - origin).DotProduct(direction);
        }

        return UnitManager.FootToMm(sum / corners.Length);
    }

    private List<PlanLineDimensioner.PickedFace> Faces(DimLine line, Line geometry)
        => PlanLineDimensioner.CollectReferences(view, geometry, RoomLineDimensionIdCollector.CollectBoundElementIds(line), cache);
}
