using Autodesk.Revit.DB;
using ClashWorksModule.Core;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

internal static class ClashGeometryBounds
{
    public static Box3D? FromBoundingBox(BoundingBoxXYZ? box, Transform? parentTransform = null)
    {
        if (box is null || !IsFinite(box.Min) || !IsFinite(box.Max))
        {
            return null;
        }

        XYZ[] vertices = BoundingBoxHelper.GetTransformedVertices(box, parentTransform);
        Span<(double X, double Y, double Z)> points = stackalloc (double, double, double)[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            XYZ point = vertices[i];
            points[i] = (point.X, point.Y, point.Z);
        }

        return Box3D.FromPoints(points);
    }

    public static Box3D? FromSolid(Solid solid, Transform? toTarget = null)
    {
        if (solid.Faces.Size == 0)
        {
            return null;
        }

        // Measure the transformed solid so its bounding box is computed in the target frame.
        using Solid? transformed = toTarget is null ? null : SolidUtils.CreateTransformed(solid, toTarget);
        using BoundingBoxXYZ? box = (transformed ?? solid).GetBoundingBox();
        return FromBoundingBox(box);
    }

    public static Box3D? MeasureSolids(IEnumerable<Solid> solids, Transform toTarget, double minimumVolume = 0)
    {
        Box3D? bounds = null;
        foreach (Solid solid in solids)
        {
            if (solid.Faces.Size == 0 || !(Math.Abs(solid.Volume) > minimumVolume))
            {
                continue;
            }
            if (FromSolid(solid, toTarget) is not { } box)
            {
                return null;
            }

            bounds = bounds is { } current ? current.Union(box) : box;
        }
        return bounds;
    }

    public static bool IsFinite(XYZ point) =>
        !double.IsNaN(point.X) && !double.IsInfinity(point.X)
        && !double.IsNaN(point.Y) && !double.IsInfinity(point.Y)
        && !double.IsNaN(point.Z) && !double.IsInfinity(point.Z);

    /// <summary>The bounds on one line for logs, X min..max × Y min..max × Z min..max in whole millimetres.</summary>
    public static string DescribeMm(Box3D? box) => box is { } b
        ? FormattableString.Invariant($"{UnitManager.FootToWholeMm(b.MinX)}..{UnitManager.FootToWholeMm(b.MaxX)} × {UnitManager.FootToWholeMm(b.MinY)}..{UnitManager.FootToWholeMm(b.MaxY)} × {UnitManager.FootToWholeMm(b.MinZ)}..{UnitManager.FootToWholeMm(b.MaxZ)}")
        : "none";

    /// <summary>A vector on one line for logs, X × Y × Z in whole millimetres.</summary>
    public static string DescribeMm(XYZ vector) =>
        FormattableString.Invariant($"{UnitManager.FootToWholeMm(vector.X)} × {UnitManager.FootToWholeMm(vector.Y)} × {UnitManager.FootToWholeMm(vector.Z)}");

    /// <summary>An angle on one line for logs, in degrees.</summary>
    public static string DescribeDeg(double radians) =>
        FormattableString.Invariant($"{radians * 180.0 / Math.PI:0.#}°");
}
