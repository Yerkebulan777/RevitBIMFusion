using ApartmentCalculator.Model;
using Autodesk.Revit.DB;

namespace ApartmentCalculator
{
    public class RoomGroupingService
    {
        public static List<RoomGroup> GroupRooms(Dictionary<ElementId, RoomInfo> graph, List<RoomInfo> corridors)
        {
            int groupId = 0;
            List<RoomGroup> groups = [];
            HashSet<ElementId> corridorIds = [.. corridors.Select(c => c.Room.Id)];

            foreach (RoomInfo node in graph.Values)
            {
                if (corridorIds.Contains(node.Room.Id))
                {
                    node.GroupId = -1;
                    continue;
                }
            }

            foreach (RoomInfo startNode in graph.Values)
            {
                if (startNode.GroupId == -1 && !corridorIds.Contains(startNode.Room.Id))
                {
                    RoomGroup group = new() { GroupId = groupId++, Centroid = XYZ.Zero };
                    startNode.GroupId = group.GroupId;
                    Queue<RoomInfo> queue = new();
                    queue.Enqueue(startNode);

                    while (queue.Count > 0)
                    {
                        RoomInfo current = queue.Dequeue();
                        group.Rooms.Add(current);

                        foreach (RoomInfo neighbor in current.ConnectedRooms)
                        {
                            if (neighbor.GroupId == -1 && !corridorIds.Contains(neighbor.Room.Id))
                            {
                                neighbor.GroupId = group.GroupId;
                                queue.Enqueue(neighbor);
                            }
                        }
                    }

                    group.Centroid = CalculateCentroid(group.Rooms);
                    groups.Add(group);
                }
            }

            RoomGroup corridorGroup = new()
            {
                GroupId = -1,
                Centroid = XYZ.Zero,
                Type = RoomCategoryType.Evacuation,
            };

            corridorGroup.Rooms.AddRange(corridors);
            groups.Add(corridorGroup);

            return groups;
        }

        private static XYZ CalculateCentroid(List<RoomInfo> rooms)
        {
            if (rooms.Count == 0)
            {
                return XYZ.Zero;
            }

            double sumX = 0, sumY = 0, sumZ = 0;
            foreach (RoomInfo node in rooms)
            {
                if (node.Room.Location is LocationPoint loc)
                {
                    sumX += loc.Point.X;
                    sumY += loc.Point.Y;
                    sumZ += loc.Point.Z;
                }
            }

            return new XYZ(sumX / rooms.Count, sumY / rooms.Count, sumZ / rooms.Count);
        }
    }
}
