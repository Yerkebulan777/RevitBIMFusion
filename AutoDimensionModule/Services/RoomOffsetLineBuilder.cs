using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomOffsetLineBuilder
{
    // Поправка читает зазор до сдвига. На линии остаётся зазор уже сдвинутой оси.
    public static List<DimLine> ApplyOffset(
        IReadOnlyList<DimLine> lines,
        IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        return [.. lines.Select(line =>
        {
            DimLine measured = line with
            {
                WallAxisGapMm = PlanWallAxes.AxisGapMm(line.Span, walls),
            };
            double next = measured.PerpOffset + UnitManager.MmToFoot(OffsetMm(measured));
            DimLine shifted = measured with { PerpOffset = next };
            return shifted with { WallAxisGapMm = PlanWallAxes.AxisGapMm(shifted.Span, walls) };
        })];
    }

    internal static double OffsetMm(DimLine line)
    {
        double maxIsoperimetricAreaFtSq = line.Rooms.Max(static room => room.IsoperimetricAreaFtSq);
        double isoperimetricAreaM2 = UnitManager.FootSqToMeterSq(maxIsoperimetricAreaFtSq);
        XYZ shiftNormal = line.ShiftNormal;
        return DimensionThresholds.ResolveRoomOffsetMm(shiftNormal.X, shiftNormal.Y)
            + DimensionThresholds.ResolveRoomOffsetGapCorrectionMm(isoperimetricAreaM2, line.WallAxisGapMm)
            + line.Rooms.Max(room => DimensionThresholds.ResolveRoomOffsetShapeCorrectionMm(
                UnitManager.FootSqToMeterSq(room.IsoperimetricAreaFtSq), line.WallAxisGapMm, room.ShapeComplexity))
            + DimensionThresholds.ResolveRoomOffsetShortLineMm(UnitManager.FootToWholeMm(line.Length));
    }

    // Части хорды остаются на одной линии. Отсева линий по весу нет: дыра в ряду — разрыв, склейка его не всегда закрывает.
    // Вес и Id задаёт сбор.
    internal static DimLine BuildFinishLine(
        Line finish,
        Room room,
        RoomRef roomRef,
        double cutZ,
        TraceIds traceIds)
    {
        XYZ startPoint = finish.GetEndPoint(0);
        XYZ endPoint = finish.GetEndPoint(1);

        XYZ roomSideNormal = GeometryHelper.ResolveRoomSideNormal(
            finish,
            room,
            null,
            DimensionThresholds.RoomInteriorStepMm,
            DimensionThresholds.RoomPolygonProbeMm);

        XYZ start = new(startPoint.X, startPoint.Y, cutZ);
        XYZ end = new(endPoint.X, endPoint.Y, cutZ);
        XYZ hint = new(roomSideNormal.X, roomSideNormal.Y, 0);

        XYZ direction = VectorHelper.CanonicalGridDirection(end - start);
        XYZ shiftNormal = VectorHelper.ShiftToward(direction, hint);
        RoomLineCornerJoin.AxisSpan span = RoomLineCornerJoin.Of(start, end, direction, shiftNormal);

        return new DimLine(
            span.Direction,
            span.ShiftNormal,
            span.AlongMin,
            span.AlongMax,
            span.PerpOffset,
            [roomRef])
        {
            Chords = [finish],
            TraceId = traceIds.Next(),
        };
    }
}
