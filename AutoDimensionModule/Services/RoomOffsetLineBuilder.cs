using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomOffsetLineBuilder
{
    // Finish-линия на каждую хорду: части длинной хорды остаются на одной линии.
    // Room — только для ResolveRoomSideNormal (полигон); на сегменте уже RoomRef.
    // Отсева здесь нет: любая дыра в ряду сегментов — разрыв контура, который merge
    // (along-gap 500 мм, RoomHole ×3) перекрывает не всегда. Невидимое на виде уже свёрнуто в вес Invisible
    // и срезается по длине.
    public static List<DimLine> Build(
        IReadOnlyList<IReadOnlyList<RoomBoundarySegment>> chords,
        Room room,
        double cutZ)
    {
        return [.. chords.Select(chord => BuildFinishLine(chord, room, cutZ))];
    }

    private static BoundaryWeight BestWeight(IReadOnlyList<RoomBoundarySegment> segments)
    {
        BoundaryWeight weight = segments[0].Weight;
        for (int index = 1; index < segments.Count; index++)
        {
            if (segments[index].Weight < weight)
            {
                weight = segments[index].Weight;
            }
        }

        return weight;
    }

    // Поправка читает зазор до сдвига. На линии остаётся зазор уже сдвинутой оси.
    public static List<DimLine> ApplyOffset(
        IReadOnlyList<DimLine> lines,
        IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        return [.. lines.Select(line =>
        {
            DimLine measured = RoomHolePairResolver.Measure(line, walls);
            DimLine shifted = measured with
            {
                PerpOffset = measured.PerpOffset + UnitManager.MmToFoot(OffsetMm(measured)),
            };
            return RoomHolePairResolver.Measure(shifted, walls);
        })];
    }

    internal static double OffsetMm(DimLine line)
    {
        double maxIsoperimetricAreaFtSq = line.Rooms.Max(static room => room.IsoperimetricAreaFtSq);
        double isoperimetricAreaM2 = UnitManager.FootSqToMeterSq(maxIsoperimetricAreaFtSq);
        XYZ normal = line.Perpendicular;
        return DimensionThresholds.ResolveRoomOffsetMm(isoperimetricAreaM2, normal.X, normal.Y)
            + DimensionThresholds.ResolveRoomOffsetGapCorrectionMm(line.WallGapMm);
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

        return new DimLine(
            direction,
            perpendicular,
            Math.Min(alongStart, alongEnd),
            Math.Max(alongStart, alongEnd),
            perpOffset,
            pieces)
        {
            Weight = BestWeight(pieces),
            TraceId = DimLineJournal.NextId(),
        };
    }
}
