using ApartmentCalculator.Model;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace ApartmentCalculator
{
    public class RoomGraphBuilder
    {
        public static Dictionary<ElementId, RoomInfo> BuildGraph(IList<Room> rooms, IList<DoorInfo> doors)
        {
            Dictionary<ElementId, RoomInfo> graph = new();

            foreach (Room room in rooms)
            {
                if (RoomAssigner.TryGetMapping(room, out RoomMapItem mapping))
                {
                    RoomInfo node = new(room, mapping.Index, mapping.Designation)
                    {
                        Mapping = mapping
                    };
                    graph[room.Id] = node;
                }
            }

            foreach (DoorInfo door in doors)
            {
                RoomInfo fromNode = null;
                RoomInfo toNode = null;

                if (door.FromRoomId != null && graph.TryGetValue(door.FromRoomId, out fromNode))
                {
                    fromNode.Doors.Add(door);
                }
                if (door.ToRoomId != null && graph.TryGetValue(door.ToRoomId, out toNode))
                {
                    toNode.Doors.Add(door);
                }

                if (fromNode != null && toNode != null)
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
