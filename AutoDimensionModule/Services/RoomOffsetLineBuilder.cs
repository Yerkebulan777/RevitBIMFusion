using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomOffsetLineBuilder
{
    // Finish-линия на каждый сырой сегмент: inward-нормаль и оси без табличного сдвига.
    // Room — только для ResolveRoomSideNormal (полигон); на сегменте уже RoomRef.
    // Отсева здесь нет: любая дыра в ряду сегментов — разрыв контура на стадии 02, который merge
    // (along-gap 1000 мм) перекрывает не всегда. Невидимое на виде уже свёрнуто в вес Invisible
    // (шаг 2.5a) и срезается по длине на стадии 07.
    public static List<RoomLine> Build(
        IReadOnlyList<RoomBoundarySegment> boundaries,
        Room room,
        double cutZ)
    {
        var built = new List<RoomLine>(boundaries.Count);

        foreach (RoomBoundarySegment boundary in boundaries)
        {
            if (TryBuildFinishLine(boundary, room, cutZ, out RoomLine? line))
            {
                built.Add(line);
            }
        }

        return built;
    }

    // Табличный inward-offset после merge: площадь — max среди Rooms, длина — всей линии.
    public static List<RoomLine> ApplyOffset(IReadOnlyList<RoomLine> lines)
    {
        var offset = new List<RoomLine>(lines.Count);

        foreach (RoomLine line in lines)
        {
            double offsetFt = UnitManager.MmToFoot(OffsetMm(line));
            double newPerpOffset = line.PerpOffset + offsetFt;
            offset.Add(line with { PerpOffset = newPerpOffset });
        }

        return offset;
    }

    // Те же признаки, что у ApplyOffset: max площадь Rooms, длина линии, знак inward-нормали.
    internal static double OffsetMm(RoomLine line)
    {
        double maxAreaFtSq = line.Rooms.Max(static room => room.AreaFtSq);
        double roomAreaM2 = UnitManager.FootSqToMeterSq(maxAreaFtSq);
        double lengthMm = UnitManager.FootToWholeMm(line.AlongMax - line.AlongMin);
        XYZ normal = line.Perpendicular;
        return DimensionThresholds.ResolveRoomOffsetMm(roomAreaM2, lengthMm, normal.X, normal.Y);
    }

    private static bool TryBuildFinishLine(
        RoomBoundarySegment boundary,
        Room room,
        double cutZ,
        out RoomLine line)
    {
        line = null!;

        Line finish = boundary.Segment;

        XYZ startPoint = finish.GetEndPoint(0);
        XYZ endPoint = finish.GetEndPoint(1);
        XYZ span = endPoint - startPoint;
        if (span.IsZeroLength())
        {
            return false;
        }

        XYZ roomSideNormal = GeometryHelper.ResolveRoomSideNormal(
            finish,
            room,
            null,
            DimensionThresholds.RoomInteriorStepMm,
            DimensionThresholds.RoomPolygonProbeMm);

        XYZ start = new(startPoint.X, startPoint.Y, cutZ);
        XYZ end = new(endPoint.X, endPoint.Y, cutZ);
        XYZ hint = new(roomSideNormal.X, roomSideNormal.Y, 0);

        XYZ direction = (end - start).Normalize();
        bool flipCanonical = direction.X < -1e-9 || (Math.Abs(direction.X) < 1e-9 && direction.Y < 0);
        if (flipCanonical)
        {
            direction = direction.Negate();
        }

        XYZ perpendicular = XYZ.BasisZ.CrossProduct(direction);
        double hintAlongPerp = hint.DotProduct(perpendicular);
        if (hintAlongPerp < 0)
        {
            perpendicular = perpendicular.Negate();
        }

        double alongStart = start.DotProduct(direction);
        double alongEnd = end.DotProduct(direction);
        XYZ midPoint = finish.Evaluate(0.5, true);
        XYZ mid = new(midPoint.X, midPoint.Y, cutZ);
        double perpOffset = mid.DotProduct(perpendicular);

        line = new RoomLine(
            direction,
            perpendicular,
            Math.Min(alongStart, alongEnd),
            Math.Max(alongStart, alongEnd),
            perpOffset,
            [boundary]);

        return true;
    }
}
