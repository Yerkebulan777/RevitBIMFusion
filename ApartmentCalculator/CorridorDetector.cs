using ApartmentCalculator.Model;
using Autodesk.Revit.DB;

namespace ApartmentCalculator
{
    // ============================================================================
    // CORRIDOR DETECTOR
    // ============================================================================

    public class CorridorDetector
    {
        private const double MAJOR_DOOR_THRESHOLD_MM = 1000.0;
        private const int MIN_DOORS_COUNT = 3;

        public static List<RoomNode> DetectCorridors(
            Dictionary<ElementId, RoomNode> graph,
            List<DoorInfo> allDoors)
        {
            List<RoomNode> corridors = [];

            foreach (RoomNode node in graph.Values)
            {
                if (IsCorridorByName(node) && IsCorridorByTopology(node, allDoors))
                {
                    corridors.Add(node);
                }
            }

            return corridors;
        }

        private static bool IsCorridorByName(RoomNode node)
        {
            if (node.Mapping == null)
            {
                return false;
            }

            string designation = node.Mapping.Designation.ToLower();
            return designation.Contains("коридор") ||
                   designation.Contains("холл") ||
                   designation.Contains("лк") ||
                   designation.Contains("моп");
        }

        private static bool IsCorridorByTopology(RoomNode node, List<DoorInfo> allDoors)
        {
            List<DoorInfo> nodeDoors = allDoors
                .Where(d => d.HasFromRoom?.Id == node.Room.Id || d.HasToRoom?.Id == node.Room.Id)
                .ToList();

            int majorDoorsCount = nodeDoors.Count(d => DoorAnalyzer.IsMajorDoor(d, MAJOR_DOOR_THRESHOLD_MM));
            bool hasExteriorDoor = nodeDoors.Any(d => d.IsExterior);
            bool hasStairs = HasNearbyStairs(node);

            return majorDoorsCount >= MIN_DOORS_COUNT || (majorDoorsCount >= 2 && (hasExteriorDoor || hasStairs));
        }

        private static bool HasNearbyStairs(RoomNode node)
        {
            string roomName = node.Room.Name.ToLower();
            return roomName.Contains("лестн") || roomName.Contains("лк");
        }
    }
}
