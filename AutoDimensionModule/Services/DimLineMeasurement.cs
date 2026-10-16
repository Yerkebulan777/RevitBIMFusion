using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Revit собирает грани и коллизии; преобразование в факты и счёт общее с тестами.
internal static class DimLineMeasurement
{
    internal readonly record struct Face(XYZ[] Corners, long HostId, WitnessHost Host);

    internal static DimLine Scored(DimLine line, Line? geometry, IReadOnlyList<Face> faces, int collisionCount)
    {
        if (geometry is null)
        {
            // Без геометрии коллизии неизвестны: линия не получает лучший балл k.
            return line.WithScore([], DimLineScore.WorstCollisions) with { ReferenceAlongFt = [], ReferenceFaces = [] };
        }

        XYZ origin = geometry.GetEndPoint(0);
        XYZ direction = geometry.Direction;
        var alongMm = new double[faces.Count];
        var alongFt = new double[faces.Count];
        var keys = new HashSet<FaceKey>();
        for (int i = 0; i < faces.Count; i++)
        {
            // Углы грани (у Grid — концы оси) проецируются в одну опору.
            XYZ center = VectorHelper.CalculateCentroid(faces[i].Corners);
            double distance = (center - origin).DotProduct(direction);
            alongMm[i] = UnitManager.FootToMm(distance);
            alongFt[i] = center.DotProduct(line.Direction);
            // Grid общий для всего плана: как на шаге 12, общей гранью не считается.
            if (faces[i].Host != WitnessHost.Grid)
            {
                keys.Add(new(faces[i].HostId, center.X, center.Y, center.Z));
            }
        }

        Array.Sort(alongFt);
        return line.WithScore(alongMm, collisionCount) with { ReferenceAlongFt = alongFt, ReferenceFaces = [.. keys] };
    }
}
