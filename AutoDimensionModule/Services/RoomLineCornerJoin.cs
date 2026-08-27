using GeometryUtils;

namespace AutoDimensionModule.Services;

internal static class RoomLineCornerJoin
{
    internal readonly record struct AxisSpan(
        TopologyPoint Direction,
        TopologyPoint Perpendicular,
        double AlongMin,
        double AlongMax,
        double PerpOffset);

    internal static TopologyPoint PointAt(AxisSpan span, double along) =>
        (span.Direction * along) + (span.Perpendicular * span.PerpOffset);
}
