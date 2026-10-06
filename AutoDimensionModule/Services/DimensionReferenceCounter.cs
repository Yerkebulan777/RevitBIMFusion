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
            alongMm[i] = UnitManager.FootToMm((Center(faces[i].Corners) - origin).DotProduct(direction));
        }

        return line.WithScore(alongMm);
    }

    internal List<PlanLineDimensioner.PickedFace> Faces(DimLine line)
        => line.TryToLine(PlanDimensionSettings.CutZ) is Line geometry ? Faces(line, geometry) : [];

    // Грань перпендикулярна линии: углы (у Grid — концы оси) на одном месте вдоль неё; положение — по центру углов.
    private static XYZ Center(XYZ[] corners)
    {
        XYZ sum = XYZ.Zero;
        foreach (XYZ corner in corners)
        {
            sum += corner;
        }

        return sum / corners.Length;
    }

    private List<PlanLineDimensioner.PickedFace> Faces(DimLine line, Line geometry)
        => PlanLineDimensioner.CollectReferences(view, geometry, RoomLineDimensionIdCollector.CollectBoundElementIds(line), cache);
}
