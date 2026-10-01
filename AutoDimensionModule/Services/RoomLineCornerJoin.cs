using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal static class RoomLineCornerJoin
{
    internal readonly record struct AxisSpan(
        XYZ Direction,
        XYZ ShiftNormal,
        double AlongMin,
        double AlongMax,
        double PerpOffset)
    {
        internal double Length => AlongMax - AlongMin;

        // Та же ось, нормаль сдвига назад.
        internal AxisSpan Reversed => this with { ShiftNormal = ShiftNormal.Negate(), PerpOffset = -PerpOffset };
    }

    // Ось отрезка в базисе direction / shiftNormal. Концы упорядочены вдоль direction.
    internal static AxisSpan Of(XYZ start, XYZ end, XYZ direction, XYZ shiftNormal)
    {
        double alongStart = start.DotProduct(direction);
        double alongEnd = end.DotProduct(direction);
        return new AxisSpan(
            direction,
            shiftNormal,
            Math.Min(alongStart, alongEnd),
            Math.Max(alongStart, alongEnd),
            start.DotProduct(shiftNormal));
    }

    internal static XYZ PointAt(AxisSpan span, double along, double cutZ = 0)
    {
        XYZ alongVector = span.Direction * along;
        XYZ offsetVector = span.ShiftNormal * span.PerpOffset;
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
