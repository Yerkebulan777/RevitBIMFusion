using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

public static class CurveHelper
{
    /// <summary>
    /// Тесселяция кривой на прямые пары точек. Пара короче minSegmentLength пропускается —
    /// нужно перед Line.CreateBound, у которого более жёсткий допуск, чем у геометрии тесселляции.
    /// </summary>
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
