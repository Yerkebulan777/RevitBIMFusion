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

    /// <summary>Отрезок наружной грани: концы оси смещены к центру ShellLayerType.Exterior.</summary>
    public static bool TryGetOuterFaceSegment(Wall wall, out XYZ outerStart, out XYZ outerEnd, out XYZ outerMid)
    {
        outerStart = XYZ.Zero;
        outerEnd = XYZ.Zero;
        outerMid = XYZ.Zero;

        if (wall.Location is not LocationCurve lc || lc.Curve is not Line line)
        {
            return false;
        }

        XYZ axisMid = line.Evaluate(0.5, true);
        XYZ towardExterior;

        if (TryGetExteriorFaceCenter(wall, out XYZ faceCenter))
        {
            towardExterior = faceCenter - axisMid;
            if (towardExterior.IsZeroLength())
            {
                return false;
            }

            towardExterior = towardExterior.Normalize();
        }
        else
        {
            XYZ orient = wall.Orientation;
            if (orient.IsZeroLength())
            {
                return false;
            }

            towardExterior = orient.Normalize();
        }

        double halfWidth = wall.Width * 0.5;
        outerStart = line.GetEndPoint(0) + (towardExterior * halfWidth);
        outerEnd = line.GetEndPoint(1) + (towardExterior * halfWidth);
        outerMid = new XYZ(
            (outerStart.X + outerEnd.X) * 0.5,
            (outerStart.Y + outerEnd.Y) * 0.5,
            (outerStart.Z + outerEnd.Z) * 0.5);

        return true;
    }
}
