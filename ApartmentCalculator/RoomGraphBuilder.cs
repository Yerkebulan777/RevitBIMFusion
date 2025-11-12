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

            return graph;
        }
    }
}
