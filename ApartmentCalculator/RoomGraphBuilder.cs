using ApartmentCalculator.Model;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace ApartmentCalculator
{
    public class RoomGraphBuilder
    {
        public static Dictionary<ElementId, RoomInfo> BuildGraph(IList<Room> rooms, IList<DoorInfo> doors)
        {
            Dictionary<ElementId, RoomInfo> graph = [];

            foreach (Room room in rooms)
            {
                if (RoomMappingManager.TryGetMapping(room, out RoomMapItem? mapping))
                {
                    RoomInfo roomInfo = new(room, mapping!);
                    graph[room.Id] = roomInfo;
                }
            }

            foreach (DoorInfo door in doors)
            {
                if (door.FromRoomId != null && graph.TryGetValue(door.FromRoomId, out RoomInfo? fromNode))
                {
                    fromNode.Doors.Add(door);
                }
                if (door.ToRoomId != null && graph.TryGetValue(door.ToRoomId, out RoomInfo? toNode))
                {
                    toNode.Doors.Add(door);
                }
            }

            return graph;
        }
    }
}
