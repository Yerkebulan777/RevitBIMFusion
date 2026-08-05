using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Отладочная отрисовка линий помещений.</summary>
public static class RoomDimensionService
{
    private static readonly double _endpointGap = UnitManager.MmToFoot(DimensionThresholds.EndpointGapMm);
    private static readonly Color _roomBoundingOffColor = new(255, 0, 0);

    public static int DrawDebugLines(Document doc, View view, IReadOnlyList<RoomLine> chains, ILogger? logger = null)
    {
        logger?.LogInformation("Шаг 2d debug: линии размещения, цепочек={Total}", chains.Count);

        Dictionary<ElementId, int> roomOrder = BuildRoomOrder(chains);

        int drawn = 0;

        for (int index = 0; index < chains.Count; index++)
        {
            RoomLine chain = chains[index];

            if (!TryBuildDimensionLine(view, chain, out Line dimLine))
            {
                continue;
            }

            logger?.LogDebug(
                "Цепочка debug #{Index}: L={LengthMm:F0} mm, perp={PerpMm:F0} mm, room={RoomNumber} ({RoomId}), merged={MergedRooms}",
                index,
                UnitManager.FootToMm(dimLine.Length),
                UnitManager.FootToMm(chain.MergedPerpOffset),
                chain.Rooms[0].Number,
                chain.Rooms[0].Id,
                chain.Rooms.Count);

            int roomIndex = roomOrder[chain.Rooms[0].Id];
            Color color = chain.Rooms.Count > 1
                ? PlanDebugLineHelper.MergedRoomColor
                : PlanDebugLineHelper.GetRoomColor(roomIndex);

            if (PlanDebugLineHelper.TryDraw(doc, view, dimLine, color, PlanDebugLineHelper.DefaultWeight, logger, "Комната debug"))
            {
                drawn++;
            }
        }

        logger?.LogInformation("Шаг 2d debug: нарисовано {Drawn} из {Total} линий комнат", drawn, chains.Count);

        if (drawn == 0 && chains.Count > 0)
        {
            logger?.LogWarning("Все отладочные линии комнат отклонены DetailLine API — см. «Диагноз #N» выше");
        }

        return drawn;
    }

    /// <summary>
    /// Красные оси стен, у которых шаг 1.5 выключил Room Bounding (вместо finish-линии помещения).
    /// </summary>
    public static int DrawRoomBoundingOffAxes(
        Document doc,
        View view,
        IReadOnlyList<Wall> walls,
        ILogger? logger = null)
    {
        if (walls.Count == 0)
        {
            return 0;
        }

        int drawn = 0;

        foreach (Wall wall in walls)
        {
            if (wall.Location is not LocationCurve { Curve: Curve curve })
            {
                logger?.LogDebug(
                    "Шаг 1.5 debug: стена {ElementId} без LocationCurve — пропуск красной оси",
                    wall.Id);
                continue;
            }

            IList<XYZ> points = curve.Tessellate();

            for (int index = 0; index < points.Count - 1; index++)
            {
                XYZ start = points[index];
                XYZ end = points[index + 1];

                if (start.DistanceTo(end) < 1e-9)
                {
                    continue;
                }

                Line axis = Line.CreateBound(start, end);

                if (PlanDebugLineHelper.TryDraw(
                        doc,
                        view,
                        axis,
                        _roomBoundingOffColor,
                        PlanDebugLineHelper.DefaultWeight,
                        logger,
                        "Room Bounding off"))
                {
                    drawn++;
                }
            }
        }

        logger?.LogInformation(
            "Шаг 1.5 debug: красных осей Room Bounding off={Drawn} (стен={Walls})",
            drawn,
            walls.Count);

        return drawn;
    }

    private static Dictionary<ElementId, int> BuildRoomOrder(IReadOnlyList<RoomLine> chains)
    {
        var roomOrder = new Dictionary<ElementId, int>();

        foreach (RoomLine chain in chains)
        {
            if (chain.Rooms.Count == 0)
            {
                continue;
            }

            ElementId roomId = chain.Rooms[0].Id;

            if (!roomOrder.ContainsKey(roomId))
            {
                roomOrder[roomId] = roomOrder.Count;
            }
        }

        return roomOrder;
    }

    public static bool TryBuildDimensionLine(View view, RoomLine mergedLine, out Line dimLine)
    {
        dimLine = null!;

        double span = mergedLine.AlongMax - mergedLine.AlongMin;

        if (span < 1e-9)
        {
            return false;
        }

        double padding = _endpointGap;

        // padding применяется к along-проекциям здесь (доменная логика отступа линии размера),
        // сборку самой Line делегируем в CanonicalLineBuilder — единственное место формулы.
        dimLine = CanonicalLineBuilder.Build(
            mergedLine.Direction,
            mergedLine.InwardNormal,
            mergedLine.AlongMin - padding,
            mergedLine.AlongMax + padding,
            mergedLine.MergedPerpOffset,
            view.Origin.Z);
        return true;
    }
}
