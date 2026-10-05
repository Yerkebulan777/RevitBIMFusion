using System.Globalization;
using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Свои стены пары. Склейка передаёт выбранную ось, выбор победителя — ось линии, которая останется.
internal static class OwnWallAxis
{
    // null — ось не дальше порога от каждой своей параллельной стены обеих линий.
    // Иначе первое нарушение: сначала рама, потом вторая линия.
    internal static string? Miss(
        IEnumerable<RoomHoleGridReach.Axis> frameWalls,
        IEnumerable<RoomHoleGridReach.Axis> itemWalls,
        XYZ shiftNormal,
        double newPerp,
        bool shiftOpposes,
        int frameTraceId,
        int itemTraceId)
    {
        double limitMm = shiftOpposes
            ? DimensionThresholds.OppositeShiftOwnWallMaxMm
            : DimensionThresholds.SameShiftOwnWallMaxMm;
        return MissOne(frameWalls, shiftNormal, newPerp, limitMm, frameTraceId)
            ?? MissOne(itemWalls, shiftNormal, newPerp, limitMm, itemTraceId);
    }

    private static string? MissOne(
        IEnumerable<RoomHoleGridReach.Axis> walls, XYZ shiftNormal, double newPerp, double limitMm, int traceId)
        => RoomHoleGridReach.FarOwnWall(walls, shiftNormal, newPerp, limitMm) is var (wall, gap)
            ? "wall-axis #" + traceId + " " + wall.HostId + " " + WholeMm(gap) + ">" + Mm(limitMm)
            : null;

    private static string WholeMm(double feet) =>
        UnitManager.FootToWholeMm(Math.Abs(feet)).ToString("0", CultureInfo.InvariantCulture);

    private static string Mm(double millimeters) => millimeters.ToString("0", CultureInfo.InvariantCulture);
}
