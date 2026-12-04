using Autodesk.Revit.DB;
using Nice3point.Revit.Extensions;

namespace RevitUtils.Helpers;

public static class BoundingBoxHelper
{
    /// <summary>Returns the box vertices in model coordinates, optionally transformed to a parent model.</summary>
    public static XYZ[] GetTransformedVertices(BoundingBoxXYZ box, Transform? parentTransform = null)
    {
        using Transform boxTransform = box.Transform;
        using Transform? combined = parentTransform?.Multiply(boxTransform);
        Transform toTarget = combined ?? boxTransform;
        XYZ[] vertices = box.ComputeVertices();
        for (int i = 0; i < vertices.Length; i++)
        {
            vertices[i] = toTarget.OfPoint(vertices[i]);
        }

        return vertices;
    }
}
