using Autodesk.Revit.DB;

namespace DimensionModule.Services;

/// <summary>Геометрия наружной грани стены через <see cref="HostObjectUtils.GetSideFaces"/>.
/// Один источник exterior-грани: reference + центр за один GetSideFaces (раньше 2× на стену).</summary>
internal static class WallExteriorGeometry
{
    /// <summary>Reference наружной грани (первый SideFace Exterior) и её центр.</summary>
    public static bool TryGetExteriorFace(Wall wall, out Reference reference, out XYZ center)
    {
        reference = null!;
        center = XYZ.Zero;

        IList<Reference> faceRefs = HostObjectUtils.GetSideFaces(wall, ShellLayerType.Exterior);
        if (faceRefs.Count == 0)
        {
            return false;
        }

        reference = faceRefs[0];

        if (wall.GetGeometryObjectFromReference(faceRefs[0]) is not Face face)
        {
            return false;
        }

        BoundingBoxUV bbox = face.GetBoundingBox();
        var uv = new UV((bbox.Min.U + bbox.Max.U) * 0.5, (bbox.Min.V + bbox.Max.V) * 0.5);
        center = face.Evaluate(uv);
        return true;
    }

    /// <summary>Только центр наружной грани (без reference).</summary>
    public static bool TryGetExteriorFaceCenter(Wall wall, out XYZ center) =>
        TryGetExteriorFace(wall, out _, out center);
}
