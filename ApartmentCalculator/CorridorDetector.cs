using ApartmentCalculator.Model;
using Autodesk.Revit.DB;

namespace ApartmentCalculator
{
    public class CorridorDetector
    {
        private const int MIN_DOORS_COUNT = 3;
        private const int MAJOR_DOOR_THRESHOLD_MM = 1000;

        public static List<RoomInfo> DetectCorridors(Dictionary<ElementId, RoomInfo> graph, List<DoorInfo> allDoors)
        {
            List<RoomInfo> corridors = new();

            foreach (RoomInfo node in graph.Values)
            {
                if (IsCorridorByName(node) && IsCorridorByTopology(node, allDoors))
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

        private static bool IsCorridorByTopology(RoomInfo node, List<DoorInfo> allDoors)
        {
            List<DoorInfo> nodeDoors = allDoors.Where(d => d.FromRoomId == node.Room.Id || d.ToRoomId == node.Room.Id)
                .ToList();

            int majorDoorsCount = nodeDoors.Count(d => d.IsMajorDoor);
            bool hasExteriorDoor = nodeDoors.Any(d => d.IsExterior);
            bool hasStairs = HasNearbyStairs(node);

            return majorDoorsCount >= MIN_DOORS_COUNT || (majorDoorsCount >= 2 && (hasExteriorDoor || hasStairs));
        }

        private static bool HasNearbyStairs(RoomInfo node)
        {
            string roomName = node.Room.Name.ToLower();
            return roomName.Contains("лестн") || roomName.Contains("лк");
        }
    }
}
