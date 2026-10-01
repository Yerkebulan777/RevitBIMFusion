using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomOffsetLineBuilder
{
    // Части хорды остаются на одной линии. Отсева нет: дыра в ряду — разрыв, склейка его не всегда закрывает.
    public static List<DimLine> Build(
        IReadOnlyList<IReadOnlyList<RoomBoundarySegment>> chords,
        Room room,
        double cutZ)
    {
        return [.. chords.Select(chord => BuildFinishLine(chord, room, cutZ))];
    }

    // Поправка читает зазор до сдвига. На линии остаётся зазор уже сдвинутой оси.
    public static List<DimLine> ApplyOffset(
        IReadOnlyList<DimLine> lines,
        IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        return [.. lines.Select(line =>
        {
            DimLine measured = line with { WallGapMm = RoomHoleGridReach.AxisGapMm(line.Span, walls) };
            DimLine shifted = measured with
            {
                PerpOffset = measured.PerpOffset + UnitManager.MmToFoot(OffsetMm(measured)),
            };
            return shifted with { WallGapMm = RoomHoleGridReach.AxisGapMm(shifted.Span, walls) };
        })];
    }

    internal static double OffsetMm(DimLine line)
    {
        double maxIsoperimetricAreaFtSq = line.Rooms.Max(static room => room.IsoperimetricAreaFtSq);
        double isoperimetricAreaM2 = UnitManager.FootSqToMeterSq(maxIsoperimetricAreaFtSq);
        XYZ shiftNormal = line.ShiftNormal;
        return DimensionThresholds.ResolveRoomOffsetMm(shiftNormal.X, shiftNormal.Y)
            + DimensionThresholds.ResolveRoomOffsetGapCorrectionMm(isoperimetricAreaM2, line.WallGapMm);
    }

    private static DimLine BuildFinishLine(
        IReadOnlyList<RoomBoundarySegment> pieces,
        Room room,
        double cutZ)
    {
        Line finish = Line.CreateBound(pieces[0].Segment.GetEndPoint(0), pieces[^1].Segment.GetEndPoint(1));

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
            pieces)
        {
            Weight = pieces.Select(static segment => segment.Weight).Combine(),
            TraceId = DimLineJournal.NextId(),
        };
    }
}
