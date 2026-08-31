using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal readonly record struct AxisTarget(XYZ Start, XYZ Direction, double Length, double HalfWidth, ElementId Id)
{
    public static bool TryCreate(Line axis, double halfWidth, ElementId id, double cutZ, out AxisTarget target)
    {
        XYZ start = axis.GetEndPoint(0);
        XYZ delta = axis.GetEndPoint(1) - start;
        var planarDelta = new XYZ(delta.X, delta.Y, 0);

        if (planarDelta.IsZeroLength())
        {
            target = default;
            return false;
        }

        XYZ cutStart = new(start.X, start.Y, cutZ);
        target = new AxisTarget(cutStart, planarDelta.Normalize(), axis.ApproximateLength, halfWidth, id);
        return true;
    }
}
