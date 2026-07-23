using Autodesk.Revit.DB;

namespace DimensionModule.Services;

/// <summary>Геометрия наружной грани стены через <see cref="HostObjectUtils.GetSideFaces"/>.</summary>
internal static class WallExteriorGeometry
{
    public static bool TryGetExteriorFaceCenter(Wall wall, out XYZ center)
    {
        center = XYZ.Zero;

        IList<Reference> faceRefs = HostObjectUtils.GetSideFaces(wall, ShellLayerType.Exterior);
        if (faceRefs.Count == 0)
        {
            return false;
        }

        if (wall.GetGeometryObjectFromReference(faceRefs[0]) is not Face face)
        {
            return false;
        }

        BoundingBoxUV bbox = face.GetBoundingBox();
        var uv = new UV((bbox.Min.U + bbox.Max.U) * 0.5, (bbox.Min.V + bbox.Max.V) * 0.5);
        center = face.Evaluate(uv);
        return true;
    }
}
