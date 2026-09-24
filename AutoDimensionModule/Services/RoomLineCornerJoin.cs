using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal static class RoomLineCornerJoin
{
    internal readonly record struct AxisSpan(
        XYZ Direction,
        XYZ Perpendicular,
        double AlongMin,
        double AlongMax,
        double PerpOffset)
    {
        internal double Length => AlongMax - AlongMin;
    }

    internal static XYZ PointAt(AxisSpan span, double along, double cutZ = 0)
    {
        XYZ alongVector = span.Direction * along;
        XYZ offsetVector = span.Perpendicular * span.PerpOffset;
        XYZ elevation = XYZ.BasisZ * cutZ;
        return alongVector + offsetVector + elevation;
    }

    internal static XyBox PaddedEnvelope(AxisSpan span, double pad)
    {
        XYZ start = PointAt(span, span.AlongMin);
        XYZ end = PointAt(span, span.AlongMax);
        return XyBox.FromCorners(start.X, start.Y, end.X, end.Y, pad);
    }
}
