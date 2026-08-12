using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal readonly record struct AxisTarget(XYZ Start, XYZ Direction, double Length, double HalfWidth)
{
    public static bool TryCreate(Line axis, double halfWidth, out AxisTarget target)
    {
        XYZ start = axis.GetEndPoint(0);
        XYZ delta = axis.GetEndPoint(1) - start;
        var planarDelta = new XYZ(delta.X, delta.Y, 0);

        if (planarDelta.IsZeroLength())
        {
            target = default;
            return false;
        }

        target = new AxisTarget(start, planarDelta.Normalize(), axis.ApproximateLength, halfWidth);
        return true;
    }
}
