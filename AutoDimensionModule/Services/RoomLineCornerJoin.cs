using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal static class RoomLineCornerJoin
{
    internal readonly record struct AxisSpan(
        XYZ Direction,
        XYZ Perpendicular,
        double AlongMin,
        double AlongMax,
        double PerpOffset);

    internal static XYZ PointAt(AxisSpan span, double along) =>
        (span.Direction * along) + (span.Perpendicular * span.PerpOffset);
}
