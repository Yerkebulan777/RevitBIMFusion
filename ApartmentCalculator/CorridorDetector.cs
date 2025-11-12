using ApartmentCalculator.Model;
using Autodesk.Revit.DB;

namespace ApartmentCalculator
{
    public class CorridorDetector
    {
        private const int CORRIDOR_AREA = 15;
        private const int CORRIDOR_DOOR_COUNT = 5;
        private const int CORRIDOR_DOOR_WIDTH = 1200;
        
        public static List<RoomInfo> DetectCorridors(Dictionary<ElementId, RoomInfo> graph, List<DoorInfo> doors)
        {
            List<RoomInfo> corridors = [];

            foreach (RoomInfo node in graph.Values)
            {
                if (IsNamedCommonArea(node) && IsCorridorByTopology(node, doors))
                {
                    corridors.Add(node);
                }
            }

            return corridors;
        }

        private static bool IsNamedCommonArea(RoomInfo roomInfo)
        {
            string roomName = roomInfo.Name.ToLower();
            return roomName.Contains("вестибюль") ||
                    roomName.Contains("коридор") ||
                    roomName.Contains("тамбур") ||
                    roomName.Contains("лестн") ||
                    roomName.Contains("холл") ||
                    roomName.Contains("лк");
        }

        private static bool IsCorridorByTopology(RoomInfo roomInfo, List<DoorInfo> doors)
        {
            List<DoorInfo> roomDoors = [.. doors.Where(d => d.FromRoomId == roomInfo.Room.Id || d.ToRoomId == roomInfo.Room.Id)];

            bool hasExteriorDoor = roomDoors.Any(d => d.IsExterior);
            bool isLargeEnough = roomInfo.RoomArea >= CORRIDOR_AREA;
            bool hasDoorWideEnough = roomDoors.Max(d => d.Width) >= CORRIDOR_DOOR_WIDTH;
            bool hasMajorDoors = roomDoors.Count(d => d.IsMajorDoor) >= CORRIDOR_DOOR_COUNT;

            return hasMajorDoors && (hasExteriorDoor || hasDoorWideEnough);
        }



    }
}
