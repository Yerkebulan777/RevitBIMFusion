using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Отладочная отрисовка линий помещений.</summary>
public static class RoomDimensionService
{
    public static int DrawDebugLines(Document doc, View view, IReadOnlyList<RoomLine> lines, ILogger? logger = null)
    {
        Dictionary<ElementId, int> roomOrder = BuildRoomOrder(lines);

        int drawn = 0;

        for (int index = 0; index < lines.Count; index++)
        {
            RoomLine line = lines[index];

            if (!TryBuildDimensionLine(view, line, out Line dimLine))
            {
                continue;
            }

            int roomIndex = roomOrder[line.Rooms[0].Id];
            Color color = line.Rooms.Count > 1
                ? PlanDebugLineHelper.MergedRoomColor
                : PlanDebugLineHelper.GetRoomColor(roomIndex);

            if (PlanDebugLineHelper.TryDraw(doc, view, dimLine, color, PlanDebugLineHelper.DefaultWeight, logger, "room-линии: комната"))
            {
                drawn++;
            }
        }

        logger?.LogInformation("room-линии: нарисовано {Drawn}/{Total}", drawn, lines.Count);

        if (drawn == 0 && lines.Count > 0)
        {
            logger?.LogWarning("room-линии: все отклонены DetailLine API");
        }

        return drawn;
    }

    private static Dictionary<ElementId, int> BuildRoomOrder(IReadOnlyList<RoomLine> lines)
    {
        var roomOrder = new Dictionary<ElementId, int>();

        foreach (RoomLine line in lines)
        {
            ElementId roomId = line.Rooms[0].Id;

            if (!roomOrder.ContainsKey(roomId))
            {
                roomOrder[roomId] = roomOrder.Count;
            }
        }

        return roomOrder;
    }

    private static bool TryBuildDimensionLine(View view, RoomLine line, out Line dimLine)
    {
        dimLine = null!;

        double span = line.AlongMax - line.AlongMin;

        if (span < 1e-9)
        {
            return false;
        }

        // along-пределы уже финальные: приходят из единого merge сквозь комнаты;
        // отдельные per-room/cross-room проходы упразднены.
        dimLine = CanonicalLineBuilder.Build(
            line.Direction,
            line.InwardNormal,
            line.AlongMin,
            line.AlongMax,
            line.MergedPerpOffset,
            view.Origin.Z);
        return true;
    }
}
