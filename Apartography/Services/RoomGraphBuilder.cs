using Apartography.Analyzers;
using Apartography.Model;
using Autodesk.Revit.DB;
using Room = Autodesk.Revit.DB.Architecture.Room;

namespace Apartography.Services
{
    public class RoomGraphBuilder
    {
        /// <summary>
        /// Построение графа помещений с связями через двери и геометрию
        /// </summary>
        public static Dictionary<ElementId, RoomInfo> BuildGraph(IList<Room> rooms, List<DoorInfo> doors, RoomMappingManager mappingManager)
        {
            Dictionary<ElementId, RoomInfo> graph = [];

            foreach (Room room in rooms)
            {
                if (mappingManager.TryGetMapping(room, out RoomMapItem? mapping))
                {
                    RoomInfo roomInfo = new(room, mapping!)
                    {
                        RoomArea = room.Area
                    };
                    graph[room.Id] = roomInfo;
                }
            }

            // Строим связи через двери
            if (doors != null && doors.Any())
            {
                BuildRoomConnectionsByDoors(graph, doors);
            }

            // Строим связи через геометрию (BoundaryAnalyzer)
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

            // Создаем пространственный индекс с размером ячейки 8000 мм
            SpatialIndex spatialIndex = new(cellSizeMm: 8000);

            spatialIndex.AddRooms(roomList);

            // Перебираем все помещения
            foreach (RoomInfo roomA in roomList)
            {
                // Получаем соседей из индекса (радиус 1 = 3x3 ячейки)
                List<RoomInfo> nearbyRooms = spatialIndex.GetNearbyRooms(roomA, radius: 1);

                foreach (RoomInfo roomB in nearbyRooms)
                {
                    // Оптимизация: избегаем двойных проверок и проверки с самим собой
                    // Проверяем пару только если ID первого меньше ID второго
                    if (roomA.Room.Id >= roomB.Room.Id)
                    {
                        continue;
                    }

                    // Если уже связаны (например, дверью), пропускаем тяжелую проверку
                    if (roomA.ConnectedRooms.Contains(roomB))
                    {
                        continue;
                    }

                    // Проверяем наличие двери между ними (для BoundaryAnalyzer)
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
