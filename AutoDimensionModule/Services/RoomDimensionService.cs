using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Отладочная отрисовка линий помещений.</summary>
public static class RoomDimensionService
{
    public static int DrawDebugLines(Document doc, View view, IReadOnlyList<RoomLine> chains, ILogger? logger = null)
    {
        logger?.LogInformation("room-линии: цепочек {Total}", chains.Count);

        Dictionary<ElementId, int> roomOrder = BuildRoomOrder(chains);

        int drawn = 0;

        for (int index = 0; index < chains.Count; index++)
        {
            RoomLine chain = chains[index];

            if (!TryBuildDimensionLine(view, chain, out Line dimLine))
            {
                continue;
            }

            int roomIndex = roomOrder[chain.Rooms[0].Id];
            Color color = chain.Rooms.Count > 1
                ? PlanDebugLineHelper.MergedRoomColor
                : PlanDebugLineHelper.GetRoomColor(roomIndex);

            if (PlanDebugLineHelper.TryDraw(doc, view, dimLine, color, PlanDebugLineHelper.DefaultWeight, logger, "room-линии: комната"))
            {
                drawn++;
            }
        }

        logger?.LogInformation("room-линии: нарисовано {Drawn}/{Total}", drawn, chains.Count);

        if (drawn == 0 && chains.Count > 0)
        {
            logger?.LogWarning("room-линии: все отклонены DetailLine API");
        }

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

        // along-пределы уже финальные: приходят из единого merge сквозь комнаты (шаг 6.6);
        // отдельные per-room/cross-room проходы упразднены.
        dimLine = CanonicalLineBuilder.Build(
            mergedLine.Direction,
            mergedLine.InwardNormal,
            mergedLine.AlongMin,
            mergedLine.AlongMax,
            mergedLine.MergedPerpOffset,
            view.Origin.Z);
        return true;
    }
}
