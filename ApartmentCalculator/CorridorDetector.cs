using ApartmentCalculator.Model;
using Autodesk.Revit.DB;
using CommonUtils.Logger;

namespace ApartmentCalculator
{
    public class CorridorDetector
    {
        private const int CORRIDOR_AREA = 15;
        private const int CORRIDOR_DOOR_COUNT = 5;
        private const int CORRIDOR_DOOR_WIDTH = 1200;
        private static readonly IModuleLogger _logger = LoggerFactory.CreateLogger<CorridorDetector>();

        public static List<RoomInfo> DetectCorridors(Dictionary<ElementId, RoomInfo> graph, List<DoorInfo> doors)
        {
            try
            {
                List<RoomInfo> corridors = [];

                Dictionary<ElementId, List<DoorInfo>> doorIndex = BuildDoorIndex(doors);
                _logger?.Debug("Создан индекс дверей: {IndexSize} записей", doorIndex.Count);
                _logger?.Debug("Граф: {GraphSize} узлов, Двери: {DoorCount}", graph.Count, doors.Count);

                foreach (RoomInfo node in graph.Values)
                {
                    try
                    {
                        if (IsNamedCommonArea(node) && IsCorridorByTopology(node, doorIndex))
                        {
                            corridors.Add(node);
                            _logger?.Debug("Обнаружен: {RoomName}", node.Room?.Name ?? "Unknown");
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning(ex.Message);
                    }
                }

                _logger?.Information("Детекция коридоров завершена. Найдено {CorridorCount} коридоров", corridors.Count);
                return corridors;
            }
            catch (Exception ex)
            {
                _logger?.Error(ex, "Критическая ошибка при детекции коридоров");
                throw new InvalidOperationException("Ошибка при детекции коридоров", ex);
            }
        }

        /// <summary>
        /// Создает индекс дверей для быстрого доступа по помещениям
        /// </summary>
        private static Dictionary<ElementId, List<DoorInfo>> BuildDoorIndex(List<DoorInfo> doors)
        {
            Dictionary<ElementId, List<DoorInfo>> doorIndex = [];

            foreach (DoorInfo door in doors)
            {
                try
                {
                    // Добавляем дверь в индекс для помещения "from"
                    if (door.FromRoomId != null)
                    {
                        if (!doorIndex.ContainsKey(door.FromRoomId))
                        {
                            doorIndex[door.FromRoomId] = [];
                        }
                        doorIndex[door.FromRoomId].Add(door);
                    }
                    // Добавляем дверь в индекс для помещения "to"
                    if (door.ToRoomId != null)
                    {
                        if (!doorIndex.ContainsKey(door.ToRoomId))
                        {
                            doorIndex[door.ToRoomId] = [];
                        }
                        doorIndex[door.ToRoomId].Add(door);
                    }
                }
                catch (Exception ex)
                {
                    _logger?.Warning("Ошибка при добавлении двери в индекс DoorId {DoorId}: {Error}", door.Door?.Id, ex.Message);
                }
            }

            return doorIndex;
        }

        private static bool IsNamedCommonArea(RoomInfo roomInfo)
        {
            try
            {
                string? roomName = roomInfo.Room?.Name?.ToLower();
                return !string.IsNullOrEmpty(roomName) && (roomName!.Contains("вестибюль") ||
                       roomName.Contains("коридор") ||
                       roomName.Contains("тамбур") ||
                       roomName.Contains("лестн") ||
                       roomName.Contains("холл") ||
                       roomName.Contains("лк"));
            }
            catch (Exception ex)
            {
                _logger?.Warning("Ошибка при проверке имени помещения {RoomId}: {Error}", roomInfo.Room?.Id, ex.Message);
                return false;
            }
        }

        private static bool IsCorridorByTopology(RoomInfo roomInfo, Dictionary<ElementId, List<DoorInfo>> doorIndex)
        {
            try
            {
                ElementId? roomId = roomInfo.Room?.Id;
                if (roomId == null)
                {
                    _logger?.Warning("Помещение без ID: {RoomName}", roomInfo.Room?.Name ?? "Unknown");
                    return false;
                }

                // Используем индекс для быстрого доступа к дверям
                if (!doorIndex.TryGetValue(roomId, out List<DoorInfo>? roomDoors))
                {
                    _logger?.Debug("Для помещения {RoomName} не найдено дверей", roomInfo.Room?.Name);
                    return false;
                }

                bool hasExteriorDoor = roomDoors.Any(d => d.IsExterior);
                bool isLargeEnough = roomInfo.RoomArea >= CORRIDOR_AREA;
                bool hasDoorWideEnough = roomDoors.Count > 0 && roomDoors.Max(d => d.Width) >= CORRIDOR_DOOR_WIDTH;
                bool hasMajorDoors = roomDoors.Count(d => d.IsMajorDoor) >= CORRIDOR_DOOR_COUNT;

                bool isCorridor = hasMajorDoors && (hasExteriorDoor || hasDoorWideEnough);

                _logger?.Debug("Анализ топологии для {RoomName}: LargeEnough={Large}, MajorDoors={Major}, WideDoor={Wide}, Exterior={Ext}, ResultHelpers={ResultHelpers}",
                    roomInfo.Room?.Name, isLargeEnough, hasMajorDoors, hasDoorWideEnough, hasExteriorDoor, isCorridor);

                return isCorridor;
            }
            catch (Exception ex)
            {
                _logger?.Warning("Ошибка при анализе топологии помещения {RoomName}: {Error}", roomInfo.Room?.Name ?? "Unknown", ex.Message);
                return false;
            }
        }


        // ✅ ДОБАВИТЬ НОВЫЙ МЕТОД (с весами):
        public static List<RoomInfo> DetectCorridorsWithWeights(Dictionary<ElementId, RoomInfo> graph, CorridorWeightCalculator calculator, CorridorWeightCalculator.GraphContext context)
        {
            // Вычислить веса
            foreach (RoomInfo room in graph.Values)
            {
                room.CorridorWeight = calculator.CalculateWeight(room, context);
            }

            // Выбрать явные коридоры
            List<RoomInfo> explicitCorridors = [.. graph.Values.Where(r => r.CorridorWeight > 1.0)];

            if (explicitCorridors.Count == 0)
            {
                // Fallback на старый метод
                return DetectCorridors(graph, doors);
            }

            // Адаптивный порог (см. IntegrationGuide.md)
            double threshold = CalculateAdaptiveThreshold(graph, explicitCorridors);

            return graph.Values.Where(r => r.CorridorWeight >= threshold).ToList();
        }


        private static double CalculateAdaptiveThreshold(Dictionary<ElementId, RoomInfo> graph, List<RoomInfo> explicitCorridors)
        {
            throw new NotImplementedException();
        }



    }
}
