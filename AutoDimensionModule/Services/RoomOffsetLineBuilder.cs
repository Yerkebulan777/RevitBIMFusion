using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.Text;

namespace AutoDimensionModule.Services;

internal static class RoomOffsetLineBuilder
{
    // Finish-линия на каждый сырой сегмент: inward-нормаль и оси без табличного сдвига.
    // Отсева здесь нет: любая дыра в ряду сегментов — разрыв контура на стадии 02, который merge
    // (along-gap 1000 мм) перекрывает не всегда. Невидимое на виде уже свёрнуто в вес Invisible
    // (шаг 2.5a) и срезается по длине на 6.1.
    public static List<RoomLine> Build(
        IReadOnlyList<RoomBoundarySegment> boundaries,
        ILogger? logger = null)
    {
        var built = new List<RoomLine>(boundaries.Count);

        foreach (RoomBoundarySegment boundary in boundaries)
        {
            if (TryBuildFinishLine(boundary, logger, out RoomLine? line))
            {
                built.Add(line);
            }
        }

        if (built.Count == 0 && boundaries.Count > 0)
        {
            logger?.LogWarning(
                "{Room}: no finish lines from {BoundaryCount} segments",
                RoomLineLog.FormatRoomNumber(boundaries[0].Room),
                boundaries.Count);
        }

        return built;
    }

    // Отсев сразу после стадии 02 (до локального merge): линия реально скрытого на виде элемента
    // короче PreMergeHiddenMinLengthMm мостом не служит. Работает по построенным линиям, поэтому
    // контур 02 остаётся целым — в отличие от прежнего отсева внутри Build.
    // visibilityCache общий на все комнаты: одна проверка IsElementVisibleInView на ElementId.
    public static List<RoomLine> CullShortHidden(
        List<RoomLine> lines,
        View view,
        Dictionary<ElementId, bool> visibilityCache,
        StringBuilder hiddenShortIds,
        ref int hiddenShortCount)
    {
        var kept = new List<RoomLine>(lines.Count);

        foreach (RoomLine line in lines)
        {
            RoomBoundarySegment boundary = line.Segments[0];

            if (IsShortReallyHidden(boundary, view, visibilityCache))
            {
                hiddenShortCount++;

                // Длина = размер дыры, которую отсев оставляет в контуре после стадии 02:
                // по ней видно, перекроет ли её merge (along-gap 1000 мм).
                RoomLineLog.AppendIdWithMm(
                    hiddenShortIds,
                    boundary.BoundaryElementId,
                    UnitManager.FootToWholeMm(boundary.Segment.ApproximateLength));
                continue;
            }

            kept.Add(line);
        }

        return kept;
    }

    // Реально скрыт на виде и длина < PreMergeHiddenMinLengthMm → не мост и не линия.
    private static bool IsShortReallyHidden(
        RoomBoundarySegment boundary,
        View view,
        Dictionary<ElementId, bool> visibilityCache)
    {
        ElementId id = boundary.BoundaryElementId;
        if (id == ElementId.InvalidElementId)
        {
            return false;
        }

        if (UnitManager.FootToWholeMm(boundary.Segment.ApproximateLength)
            >= DimensionThresholds.PreMergeHiddenMinLengthMm)
        {
            return false;
        }

        if (!visibilityCache.TryGetValue(id, out bool visible))
        {
            Element? element = view.Document.GetElement(id);
            if (element is null)
            {
                return false;
            }

            visible = view.IsElementVisibleInView(element);
            visibilityCache[id] = visible;
        }

        return !visible;
    }

    // Табличный inward-offset после merge: площадь — max среди Rooms, длина — всей линии.
    public static List<RoomLine> ApplyOffset(IReadOnlyList<RoomLine> lines, ILogger? logger = null)
    {
        var offset = new List<RoomLine>(lines.Count);
        int multiRoom = 0;
        double minOffsetMm = double.PositiveInfinity;
        double maxOffsetMm = double.NegativeInfinity;

        foreach (RoomLine line in lines)
        {
            if (line.Rooms.Count > 1)
            {
                multiRoom++;
            }

            double roomAreaM2 = UnitManager.FootSqToMeterSq(line.Rooms.Max(static room => room.Area));
            double lengthMm = UnitManager.FootToWholeMm(line.AlongMax - line.AlongMin);
            XYZ normal = TopologyXyz.ToXyz(line.Perpendicular);
            double offsetMm = DimensionThresholds.ResolveRoomOffsetMm(roomAreaM2, lengthMm, normal.X, normal.Y);
            minOffsetMm = Math.Min(minOffsetMm, offsetMm);
            maxOffsetMm = Math.Max(maxOffsetMm, offsetMm);
            offset.Add(line with { PerpOffset = line.PerpOffset + UnitManager.MmToFoot(offsetMm) });
        }

        if (offset.Count > 0)
        {
            logger?.LogDebug(
                "room-offset: {Count} lines, multi-room {Multi}, offset {Min}…{Max} mm",
                offset.Count,
                multiRoom,
                (int)Math.Round(minOffsetMm),
                (int)Math.Round(maxOffsetMm));
        }

        return offset;
    }

    private static bool TryBuildFinishLine(RoomBoundarySegment boundary, ILogger? logger, out RoomLine line)
    {
        line = null!;

        Line finish = boundary.Segment;

        if ((finish.GetEndPoint(1) - finish.GetEndPoint(0)).IsZeroLength())
        {
            return false;
        }

        XYZ roomSideNormal = GeometryHelper.ResolveRoomSideNormal(
            finish, boundary.Room, logger,
            DimensionThresholds.RoomInteriorStepMm,
            DimensionThresholds.RoomPolygonProbeMm);

        var start = TopologyXyz.ToTopologyPoint(finish.GetEndPoint(0));
        var end = TopologyXyz.ToTopologyPoint(finish.GetEndPoint(1));
        var hint = TopologyXyz.ToTopologyPoint(roomSideNormal);

        TopologyPoint direction = (end - start).Normalize();
        if (direction.X < -1e-9 || (Math.Abs(direction.X) < 1e-9 && direction.Y < 0))
        {
            direction = direction.Negate();
        }

        var perpendicular = new TopologyPoint(-direction.Y, direction.X);
        if (hint.Dot(perpendicular) < 0)
        {
            perpendicular = perpendicular.Negate();
        }

        double alongStart = start.Dot(direction);
        double alongEnd = end.Dot(direction);
        XYZ mid = finish.Evaluate(0.5, true);
        double perpOffset = mid.DotProduct(TopologyXyz.ToXyz(perpendicular));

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
