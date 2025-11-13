using ApartmentCalculator.Model;
using Autodesk.Revit.DB;
using CommonUtils.Logger;
using RevitUtils;

namespace ApartmentCalculator
{
    public class CorridorDetector
    {
        private static readonly CorridorDetectionConfig _config = CorridorDetectionConfig.GetValidatedConfig();
        private const int CORRIDOR_AREA = 15;
        private const int CORRIDOR_DOOR_COUNT = 5;
        private const int CORRIDOR_DOOR_WIDTH = 1200;
        private static readonly IModuleLogger _logger = LoggerFactory.CreateLogger<CorridorDetector>();
        

        public static List<RoomInfo> DetectCorridors(Dictionary<ElementId, RoomInfo> graph, List<DoorInfo> doors)
        {
            try
            {
                _logger?.Debug("Начинаем детекцию коридоров. Граф: {GraphSize} узлов, Двери: {DoorCount}", graph.Count, doors.Count);
                
                List<RoomInfo> corridors = [];

                // Создаем индекс дверей по помещениям для оптимизации
                Dictionary<ElementId, List<DoorInfo>> doorIndex = BuildDoorIndex(doors);
                _logger?.Debug("Создан индекс дверей: {IndexSize} записей", doorIndex.Count);

                foreach (RoomInfo node in graph.Values)
                {
                    try
                    {
                        if (IsNamedCommonArea(node) && IsCorridorByTopology(node, doorIndex))
                        {
                            corridors.Add(node);
                            _logger?.Debug("Обнаружен коридор: {RoomName} (ID: {RoomId})", node.Room?.Name ?? "Unknown", node.Room?.Id);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning("Ошибка при анализе помещения {RoomName}: {Error}", node.Room?.Name ?? "Unknown", ex.Message);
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
            var doorIndex = new Dictionary<ElementId, List<DoorInfo>>();
            
            foreach (DoorInfo door in doors)
            {
                try
                {
                    // Добавляем дверь в индекс для помещения "from"
                    if (door.FromRoomId != null)
                    {
                        if (!doorIndex.ContainsKey(door.FromRoomId))
                        {
                            doorIndex[door.FromRoomId] = new List<DoorInfo>();
                        }
                        doorIndex[door.FromRoomId].Add(door);
                    }

                    // Добавляем дверь в индекс для помещения "to"
                    if (door.ToRoomId != null)
                    {
                        if (!doorIndex.ContainsKey(door.ToRoomId))
                        {
                            doorIndex[door.ToRoomId] = new List<DoorInfo>();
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
                if (string.IsNullOrEmpty(roomName))
                {
                    _logger?.Warning("Помещение с пустым именем: RoomId {RoomId}", roomInfo.Room?.Id);
                    return false;
                }

                return roomName.Contains("вестибюль") ||
                       roomName.Contains("коридор") ||
                       roomName.Contains("тамбур") ||
                       roomName.Contains("лестн") ||
                       roomName.Contains("холл") ||
                       roomName.Contains("лк");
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
    }
}
