using ApartmentCalculator.Model;
using Autodesk.Revit.DB;

namespace ApartmentCalculator
{
    public class CorridorDetector
    {
        const int MIN_CORRIDOR_AREA = 15;
        private const int MIN_CORRIDOR_DOORS = 5;

        public static List<RoomInfo> DetectCorridors(Dictionary<ElementId, RoomInfo> graph, List<DoorInfo> doors)
        {
            List<RoomInfo> corridors = [];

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

            foreach (RoomInfo node in graph.Values)
            {
                if (IsCorridorByName(node) && IsCorridorByTopology(node, doors))
                {
                    corridors.Add(node);
                }
            }

            return corridors;
        }

        private static bool IsCorridorByName(RoomInfo node)
        {
            if (node.Mapping == null)
            {
                return false;
            }

            string designation = node.Mapping.Designation.ToLower();
            return designation.Contains("коридор") ||
                   designation.Contains("холл") ||
                   designation.Contains("лк");
        }

        private static bool IsCorridorByTopology(RoomInfo roomInfo, List<DoorInfo> doors)
        {
            List<DoorInfo> roomDoors = [.. doors.Where(d => d.FromRoomId == roomInfo.Room.Id || d.ToRoomId == roomInfo.Room.Id)];

            string roomName = roomInfo.Name.ToLower();
            bool isNamedCorridor = roomName.Contains("коридор");
            bool hasExteriorDoor = roomDoors.Any(d => d.IsExterior);
            bool isLargeEnough = roomInfo.RoomArea > MIN_CORRIDOR_AREA;
            bool hasMajorDoors = roomDoors.Count(d => d.IsMajorDoor) > MIN_CORRIDOR_DOORS;

            return hasMajorDoors && (hasExteriorDoor || isNamedCorridor);
        }



    }
}
