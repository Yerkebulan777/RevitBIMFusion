using Autodesk.Revit.DB;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Selection;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Lines;

internal static class DimLineMeasurement
{
    internal readonly record struct Face(XYZ[] Corners, long HostId, WitnessHost Host, BoundaryWeight Weight = BoundaryWeight.Invisible);

    internal static WitnessFact CreateWitnessFact(XYZ[] points, XYZ along, XYZ normal, long hostId, WitnessHost kind)
    {
        double alongSum = 0;
        double perpMin = double.PositiveInfinity;
        double perpMax = double.NegativeInfinity;
        foreach (XYZ point in points)
        {
            alongSum += point.DotProduct(along);
            double perp = point.DotProduct(normal);
            perpMin = Math.Min(perpMin, perp);
            perpMax = Math.Max(perpMax, perp);
        }

        return new WitnessFact(
            UnitManager.FootToMm(alongSum / points.Length, 9),
            UnitManager.FootToMm(perpMin, 9),
            UnitManager.FootToMm(perpMax, 9),
            hostId,
            kind);
    }

    internal static DimLine MeasureAndScoreLine(DimLine line, Line? geometry, IReadOnlyList<Face> faces, int collisionCount)
    {
        if (geometry is null)
        {
            DimLine unmeasured = line.WithScore([], DimLineScore.WorstCollisions);
            // No geometry, no outline: a stale perpendicular-wall bonus must not offset the unknown-collision penalty.
            return unmeasured with { Score = unmeasured.Score!.Value with { CrossingWalls = 0 }, ReferenceAlongFt = [], ReferenceOwners = [], ReferenceFaces = [] };
        }

        XYZ origin = geometry.GetEndPoint(0);
        XYZ direction = geometry.Direction;
        var alongMm = new double[faces.Count];
        var alongFt = new double[faces.Count];
        var owners = new FaceDuplicates.Owner[faces.Count];
        var keys = new HashSet<FaceKey>();
        for (int i = 0; i < faces.Count; i++)
        {
            XYZ center = VectorHelper.CalculateCentroid(faces[i].Corners);
            double distance = (center - origin).DotProduct(direction);
            alongMm[i] = UnitManager.FootToMm(distance);
            alongFt[i] = center.DotProduct(line.Direction);
            owners[i] = new(faces[i].HostId, faces[i].Weight);
            if (faces[i].Host != WitnessHost.Grid)
            {
                keys.Add(new(faces[i].HostId, center.X, center.Y, center.Z));
            }
        }

        Array.Sort(alongFt, owners);
        return line.WithScore(alongMm, collisionCount) with { ReferenceAlongFt = alongFt, ReferenceOwners = owners, ReferenceFaces = [.. keys] };
    }
}
