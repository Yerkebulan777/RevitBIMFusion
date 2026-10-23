using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class DimLineMeasurement
{
    internal readonly record struct Face(XYZ[] Corners, long HostId, WitnessHost Host);

    internal static DimLine MeasureAndScoreLine(DimLine line, Line? geometry, IReadOnlyList<Face> faces, int collisionCount)
    {
        if (geometry is null)
        {
            return line.WithScore([], DimLineScore.WorstCollisions) with { ReferenceAlongFt = [], ReferenceFaces = [] };
        }

        XYZ origin = geometry.GetEndPoint(0);
        XYZ direction = geometry.Direction;
        var alongMm = new double[faces.Count];
        var alongFt = new double[faces.Count];
        var keys = new HashSet<FaceKey>();
        for (int i = 0; i < faces.Count; i++)
        {
            XYZ center = VectorHelper.CalculateCentroid(faces[i].Corners);
            double distance = (center - origin).DotProduct(direction);
            alongMm[i] = UnitManager.FootToMm(distance);
            alongFt[i] = center.DotProduct(line.Direction);
            if (faces[i].Host != WitnessHost.Grid)
            {
                keys.Add(new(faces[i].HostId, center.X, center.Y, center.Z));
            }
        }

        Array.Sort(alongFt);
        return line.WithScore(alongMm, collisionCount) with { ReferenceAlongFt = alongFt, ReferenceFaces = [.. keys] };
    }
}
