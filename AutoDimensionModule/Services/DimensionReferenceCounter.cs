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
        var density = new DimensionReferenceDensity.Face[faces.Count];
        for (int i = 0; i < faces.Count; i++)
        {
            XYZ center = Center(faces[i].Corners);
            density[i] = new DimensionReferenceDensity.Face(UnitManager.FootToMm((center - origin).DotProduct(direction)), Key(faces[i].HostId, center));
        }

        return line.WithScore(density);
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

    // Одна и та же грань у разных линий: углы — вся грань из кэша геометрии, от линии не зависят. Хост и центр в целых мм.
    private static string Key(long hostId, XYZ center)
        => FormattableString.Invariant(
            $"{hostId}:{UnitManager.FootToWholeMm(center.X)}:{UnitManager.FootToWholeMm(center.Y)}:{UnitManager.FootToWholeMm(center.Z)}");

    private List<PlanLineDimensioner.PickedFace> Faces(DimLine line, Line geometry)
        => PlanLineDimensioner.CollectReferences(view, geometry, RoomLineDimensionIdCollector.CollectBoundElementIds(line), cache);
}
