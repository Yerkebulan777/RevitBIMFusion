using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

public static class CurveHelper
{
    public static IEnumerable<(XYZ Start, XYZ End)> TessellateSegments(Curve curve, double minSegmentLength)
    {
        IList<XYZ> points = curve.Tessellate();

        for (int idx = 0; idx < points.Count - 1; idx++)
        {
            if (points[idx].DistanceTo(points[idx + 1]) < minSegmentLength)
            {
                continue;
            }

            yield return (points[idx], points[idx + 1]);
        }
    }
}
