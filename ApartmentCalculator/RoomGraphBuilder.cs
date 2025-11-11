using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace ApartmentCalculator
{
    // ============================================================================
    // ROOM GRAPH BUILDER
    // ============================================================================

    public class RoomGraphBuilder
    {
        public static Dictionary<ElementId, RoomNode> BuildGraph(IList<Room> rooms, IList<DoorInfo> doors)
        {
            Dictionary<ElementId, RoomNode> graph = [];

            foreach (Room room in rooms)
            {
                RoomNode node = RoomAssigner.TryGetMapping(room, out RoomMapItem mapping)
                    ? new() { Room = room, Mapping = mapping }
                    : new()
                    {
                        Room = room,
                        Mapping = new RoomMapItem(
                            index: "0",
                            designation: "Unknown",
                            keyName: "Unknown",
                            coefficient: 1.0
                        )
                    };
                graph[room.Id] = node;
            }

            foreach (DoorInfo door in doors)
            {
                if (door.FromRoom != null && door.ToRoom != null)
                {
                    if (graph.TryGetValue(door.FromRoom.Id, out RoomNode fromNode) &&
                        graph.TryGetValue(door.ToRoom.Id, out RoomNode toNode))
                    {
                        fromNode.Neighbors.Add(toNode);
                        toNode.Neighbors.Add(fromNode);
                        fromNode.Doors.Add(door);
                        toNode.Doors.Add(door);
                    }
                }
            }

            return graph;
        }
    }
}
