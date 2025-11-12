using ApartmentCalculator.Model;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace ApartmentCalculator
{
    public class RoomGraphBuilder
    {
        /// <summary>
        /// Построение графа помещений с связями через двери
        /// </summary>
        /// <param name="rooms">Список помещений для анализа</param>
        /// <param name="doors">Список дверей для определения связей между помещениями</param>
        /// <returns>Словарь помещений с установленными связями</returns>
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

            // Если переданы двери, строим связи между помещениями
            if (doors != null && doors.Any())
            {
                BuildRoomConnections(graph, doors);
            }

            return graph;
        }

        /// <summary>
        /// Построение связей между помещениями через двери
        /// </summary>
        /// <param name="graph">Граф помещений</param>
        /// <param name="doors">Список дверей</param>
        private static void BuildRoomConnections(Dictionary<ElementId, RoomInfo> graph, List<DoorInfo> doors)
        {
            foreach (DoorInfo door in doors)
            {
                // Пропускаем двери, которые не связывают два помещения
                if (!door.IsInterior || door.FromRoomId == null || door.ToRoomId == null)
                    continue;

                // Проверяем, что оба помещения есть в графе
                if (door.FromRoomId != null && door.ToRoomId != null &&
                    graph.ContainsKey(door.FromRoomId) && graph.ContainsKey(door.ToRoomId))
                {
                    RoomInfo fromRoom = graph[door.FromRoomId];
                    RoomInfo toRoom = graph[door.ToRoomId];

                    // Добавляем связь в обе стороны
                    if (!fromRoom.Neighbors.Contains(toRoom))
                    {
                        fromRoom.Neighbors.Add(toRoom);
                        fromRoom.Doors.Add(door);
                    }

                    if (!toRoom.Neighbors.Contains(fromRoom))
                    {
                        toRoom.Neighbors.Add(fromRoom);
                        toRoom.Doors.Add(door);
                    }
                }
            }
        }
    }
}
