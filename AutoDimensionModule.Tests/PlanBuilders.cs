using Autodesk.Revit.DB;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Rooms;
using AutoDimensionModule.Walls;

namespace AutoDimensionModule.Tests;

// План-геометрия, байт-в-байт одинаковая в нескольких тестовых классах: ось линии и цепочка фактов.
internal static class PlanSpan
{
    internal static RoomLineCornerJoin.AxisSpan Line(double alongMin = 0, double alongMax = 10, double perpOffset = 0) =>
        new(new XYZ(1, 0, 0), new XYZ(0, 1, 0), alongMin, alongMax, perpOffset);

    internal static PlanWallAxes.Axis VerticalAxis(
        double x, double halfWidth = 0, double y = -20, double length = 40, long hostId = 0) =>
        new(new XYZ(x, y, 0), new XYZ(0, 1, 0), length, halfWidth, hostId);
}

internal static class TestChains
{
    internal static ChainFact Chain(params long[] hosts) => new(1, false, 1, 0, 0, [.. hosts.Select((host, i) => new WitnessFact(i * 1000, 0, 0, host, WitnessHost.Crossing))], 3000, TraceId: 1);
}
