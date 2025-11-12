using ApartmentCalculator.Model;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace ApartmentCalculator
{
    public class RoomGraphBuilder
    {
        public static Dictionary<ElementId, RoomNode> BuildGraph(IList<Room> rooms, IList<DoorInfo> doors)
        {
            Dictionary<ElementId, RoomNode> graph = [];

            foreach (Room room in rooms)
            {
                if (RoomAssigner.TryGetMapping(room, out RoomMapItem mapping))
                {
                    RoomNode node = new() { Room = room, Mapping = mapping };
                    graph[room.Id] = node;
                }
            }

            foreach (DoorInfo door in doors)
            {
                RoomNode node;

                if (door.HasToRoom != null && graph.TryGetValue(door.HasToRoom.Id, out node))
                {
                    node.Doors.Add(door);
                }
                if (door.HasFromRoom != null && graph.TryGetValue(door.HasFromRoom.Id, out node))
                {
                    fromNode.Neighbors.Add(toNode);
                    toNode.Neighbors.Add(fromNode);
                    fromNode.Doors.Add(door);
                    toNode.Doors.Add(door);

                }
            }

            return graph;
        }
    }
}
