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
    public static List<DimLine> Build(
        IReadOnlyList<RoomBoundarySegment> boundaries,
        Room room,
        double cutZ)
    {
        var built = new List<DimLine>(boundaries.Count);

        foreach (RoomBoundarySegment boundary in boundaries)
        {
            if (TryBuildFinishLine(boundary, room, cutZ, out DimLine? line))
            {
                built.Add(line);
            }
        }

        return built;
    }

    // Табличный inward-offset после merge: площадь — max среди Rooms, длина — всей линии.
    public static List<DimLine> ApplyOffset(
        IReadOnlyList<DimLine> lines,
        IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        var offset = new List<DimLine>(lines.Count);

        foreach (DimLine line in lines)
        {
            double offsetFt = UnitManager.MmToFoot(OffsetMm(line));
            double newPerpOffset = line.PerpOffset + offsetFt;
            offset.Add(RoomHolePairResolver.Measure(line with { PerpOffset = newPerpOffset }, walls));
        }

        return offset;
    }

    internal static double OffsetMm(DimLine line)
    {
        double maxIsoperimetricAreaFtSq = line.Rooms.Max(static room => room.IsoperimetricAreaFtSq);
        double isoperimetricAreaM2 = UnitManager.FootSqToMeterSq(maxIsoperimetricAreaFtSq);
        double lengthMm = UnitManager.FootToWholeMm(line.AlongMax - line.AlongMin);
        XYZ normal = line.Perpendicular;
        return DimensionThresholds.ResolveRoomOffsetMm(isoperimetricAreaM2, lengthMm, normal.X, normal.Y);
    }

    private static bool TryBuildFinishLine(
        RoomBoundarySegment boundary,
        Room room,
        double cutZ,
        out DimLine line)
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

        line = new DimLine(
            direction,
            perpendicular,
            Math.Min(alongStart, alongEnd),
            Math.Max(alongStart, alongEnd),
            perpOffset,
            [boundary])
        {
            TraceId = DimLineJournal.NextId(),
        };

        return true;
    }
}
