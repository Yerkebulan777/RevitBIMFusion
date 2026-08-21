using GeometryUtils;

namespace AutoDimensionModule.Services;

// Осевые span-представители RoomLine для чистой геометрии без Revit: дотяг коллинеарных
// разрывов (RoomFinishGapCloser), Grid-дотяг RoomHole (RoomHoleGridReach, RoomHolePairResolver),
// дотяг до стен (RoomLineWallExtender) и Id размеров (RoomLineDimensionIds, PerimeterLineDimensionIds).
// Углы (перпендикулярные концы) не закрываются.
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
