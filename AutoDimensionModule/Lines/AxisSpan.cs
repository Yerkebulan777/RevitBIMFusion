using Autodesk.Revit.DB;

namespace AutoDimensionModule.Lines;

// Отрезок на оси: координата вдоль Direction плюс смещение по ShiftNormal.
internal readonly record struct AxisSpan(
    XYZ Direction,
    XYZ ShiftNormal,
    double AlongMin,
    double AlongMax,
    double PerpOffset)
{
    internal double Length => AlongMax - AlongMin;

    internal AxisSpan Reversed => this with { ShiftNormal = ShiftNormal.Negate(), PerpOffset = -PerpOffset };

    internal static AxisSpan Create(XYZ start, XYZ end, XYZ direction, XYZ shiftNormal)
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

    internal XYZ GetPointAt(double along, double cutZ = 0)
    {
        XYZ alongVector = Direction * along;
        XYZ offsetVector = ShiftNormal * PerpOffset;
        XYZ elevation = XYZ.BasisZ * cutZ;
        return alongVector + offsetVector + elevation;
    }

    internal XyBox CreatePaddedBounds(double pad)
    {
        XYZ start = GetPointAt(AlongMin);
        XYZ end = GetPointAt(AlongMax);
        return XyBox.FromCorners(start.X, start.Y, end.X, end.Y, pad);
    }
}
