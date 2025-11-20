using ApartmentCalculator.Model;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace ApartmentCalculator
{
    public class RoomGraphBuilder
    {
        /// <summary>
        /// Построение графа помещений с связями через двери и геометрию
        /// </summary>
        public static Dictionary<ElementId, RoomInfo> BuildGraph(IList<Room> rooms, List<DoorInfo>? doors = null)
        {
            Dictionary<ElementId, RoomInfo> graph = [];

            // Создаем RoomInfo для каждого помещения
            foreach (Room room in rooms)
            {
                if (RoomMappingManager.TryGetMapping(room, out RoomMapItem? mapping))
                {
                    RoomInfo roomInfo = new(room, mapping!)
                    {
                        RoomArea = room.Area
                    };
                    graph[room.Id] = roomInfo;
                }
            }

            // 1. Строим связи через двери
            if (doors != null && doors.Any())
            {
                BuildRoomConnectionsByDoors(graph, doors);
            }

            // 2. Строим связи через геометрию (BoundaryAnalyzer)
            BuildRoomConnectionsByGeometry(graph);

            return graph;
        }

        /// <summary>
        /// Построение связей между помещниями через двери
        /// </summary>
        private static void BuildRoomConnectionsByDoors(Dictionary<ElementId, RoomInfo> graph, List<DoorInfo> doors)
        {
            foreach (DoorInfo door in doors)
            {
                // Пропускаем двери, которые не связывают два помещения
                if (!door.IsInterior || door.FromRoomId == null || door.ToRoomId == null)
                {
                    continue;
                }

                // Проверяем, что оба помещения есть в графе
                if (door.FromRoomId != null && door.ToRoomId != null && graph.ContainsKey(door.FromRoomId) && graph.ContainsKey(door.ToRoomId))
                {
                    RoomInfo fromRoom = graph[door.FromRoomId];
                    RoomInfo toRoom = graph[door.ToRoomId];

                    ConnectRooms(fromRoom, toRoom);

                    // Добавляем информацию о двери
                    if (!fromRoom.Doors.Contains(door))
                    {
                        fromRoom.Doors.Add(door);
                    }

                    if (!toRoom.Doors.Contains(door))
                    {
                        toRoom.Doors.Add(door);
                    }
                }
            }
        }

        /// <summary>
        /// Построение связей между помещениями через анализ границ (BoundaryAnalyzer)
        /// </summary>
        private static void BuildRoomConnectionsByGeometry(Dictionary<ElementId, RoomInfo> graph)
        {
            BoundaryAnalyzer analyzer = new();
            List<RoomInfo> roomList = [.. graph.Values];

            // Перебираем все пары помещений
            // O(N^2) - для 100 помещений это 5000 проверок, что приемлемо
            for (int outerIndex = 0; outerIndex < roomList.Count; outerIndex++)
            {
                for (int innerIndex = outerIndex + 1; innerIndex < roomList.Count; innerIndex++)
                {
                    RoomInfo roomA = roomList[outerIndex];
                    RoomInfo roomB = roomList[innerIndex];

                    // Если уже связаны (например, дверью), пропускаем тяжелую проверку
                    if (roomA.ConnectedRooms.Contains(roomB))
                    {
                        continue;
                    }

                    // Проверяем наличие двери между ними (для BoundaryAnalyzer)
                    // В данном контексте мы уже обработали двери выше, но BoundaryAnalyzer
                    // использует этот флаг для ослабления требований к расстоянию.
                    // Мы можем проверить, есть ли общая дверь в списках дверей.
                    bool hasDoorConnection = HasSharedDoor(roomA, roomB);

                    if (analyzer.AreRoomsConnectedByBoundaries(roomA.Room, roomB.Room, hasDoorConnection))
                    {
                        ConnectRooms(roomA, roomB);
                    }
                }
            }
        }

        private static void ConnectRooms(RoomInfo roomA, RoomInfo roomB)
        {
            if (!roomA.ConnectedRooms.Contains(roomB))
            {
                roomA.ConnectedRooms.Add(roomB);
            }

            if (!roomB.ConnectedRooms.Contains(roomA))
            {
                roomB.ConnectedRooms.Add(roomA);
            }
        }

        private static bool HasSharedDoor(RoomInfo roomA, RoomInfo roomB)
        {
            // Простая проверка пересечения списков дверей
            return roomA.Doors.Any(roomB.Doors.Contains);
        }
    }
}
