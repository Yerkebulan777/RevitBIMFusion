# Критическая проблема: Отсутствие связей между помещениями

## Что это значит?

В алгоритме `BuildingAnalyzer` есть **логическая ошибка** в `RoomGraphBuilder.cs`, которая делает весь алгоритм группировки помещений некорректным.

### Проблема в RoomGraphBuilder.cs:

```csharp
public static Dictionary<ElementId, RoomInfo> BuildGraph(IList<Room> rooms)
{
    Dictionary<ElementId, RoomInfo> graph = [];

    foreach (Room room in rooms)
    {
        if (RoomMappingManager.TryGetMapping(room, out RoomMapItem? mapping))
        {
            RoomInfo roomInfo = new(room, mapping!);
            graph[room.Id] = roomInfo;
            // ❌ НЕТ ПОСТРОЕНИЯ СВЯЗЕЙ МЕЖДУ ПОМЕЩЕНИЯМИ!
        }
    }

    return graph; // Список RoomInfo без связей
}
```

### Что должно быть:

В `RoomInfo` есть свойство:
```csharp
public List<RoomInfo> Neighbors { get; set; } = [];
```

Но **оно никогда не заполняется**, поэтому остается пустым списком.

## Как это влияет на работу алгоритма?

### 1. Некорректная группировка в RoomGroupingService

```csharp
foreach (RoomInfo current in group.Rooms)
{
    foreach (RoomInfo neighbor in current.Neighbors) // <- Всегда пустой список!
    {
        if (neighbor.GroupId == -1 && !corridorIds.Contains(neighbor.Room.Id))
        {
            neighbor.GroupId = group.GroupId;
            queue.Enqueue(neighbor);
        }
    }
}
```

**Результат:** Каждое помещение остается в отдельной группе, вместо группировки связанных помещений в квартиры.

### 2. Невозможность обнаружения квартир

Алгоритм классификации ожидает, что в каждой группе будет несколько помещений:
```csharp
if (group.Rooms.Count < 3)
{
    return RoomCategoryType.Unknown; // Большинство групп будут "Unknown"
}
```

### 3. Коридоры не влияют на связность

Логика `RoomGroupingService` исключает коридоры из группировки:
```csharp
if (corridorIds.Contains(node.Room.Id))
{
    node.GroupId = -1;
    continue;
}
```

Но **в реальных планировках** квартиры часто связаны с коридорами через двери, а коридоры соединяют разные помещения квартиры.

## Как это исправить?

### 1. Исправленный RoomGraphBuilder

```csharp
using ApartmentCalculator.Model;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace ApartmentCalculator
{
    public class RoomGraphBuilder
    {
        public static Dictionary<ElementId, RoomInfo> BuildGraph(IList<Room> rooms, List<DoorInfo> doors)
        {
            Dictionary<ElementId, RoomInfo> graph = [];

            // Создаем RoomInfo для каждого помещения
            foreach (Room room in rooms)
            {
                if (RoomMappingManager.TryGetMapping(room, out RoomMapItem? mapping))
                {
                    RoomInfo roomInfo = new(room, mapping!);
                    graph[room.Id] = roomInfo;
                }
            }

            // ✅ КРИТИЧЕСКОЕ ИСПРАВЛЕНИЕ: Строим связи через двери
            BuildConnections(graph, doors);

            return graph;
        }

        private static void BuildConnections(Dictionary<ElementId, RoomInfo> graph, List<DoorInfo> doors)
        {
            foreach (DoorInfo door in doors)
            {
                var fromRoomId = door.FromRoomId;
                var toRoomId = door.ToRoomId;

                // Если дверь соединяет два помещения, которые есть в графе
                if (fromRoomId != null && toRoomId != null && 
                    graph.ContainsKey(fromRoomId) && graph.ContainsKey(toRoomId))
                {
                    var fromRoom = graph[fromRoomId];
                    var toRoom = graph[toRoomId];

                    // Добавляем связь в обе стороны
                    if (!fromRoom.Neighbors.Contains(toRoom))
                    {
                        fromRoom.Neighbors.Add(toRoom);
                    }
                    
                    if (!toRoom.Neighbors.Contains(fromRoom))
                    {
                        toRoom.Neighbors.Add(fromRoom);
                    }
                }
            }
        }
    }
}
```

### 2. Обновленный BuildingAnalyzer

```csharp
public List<RoomInfo> Analyze(Document doc)
{
    // ...
    
    foreach (Level level in CollectorHelper.GetSortedLevels(doc))
    {
        // ...
        
        List<Room> roomsOnLevel = GetRoomsOnLevel(level);
        List<DoorInfo> doors = DoorAnalyzer.ExtractDoors(doc, level, activePhase); // Переносим выше
        
        // ✅ Передаем doors в BuildGraph
        Dictionary<ElementId, RoomInfo> graph = RoomGraphBuilder.BuildGraph(roomsOnLevel, doors);
        
        // ...
    }
}
```

### 3. Улучшенная логика группировки с учетом коридоров

```csharp
public static List<RoomGroup> GroupRooms(Dictionary<ElementId, RoomInfo> graph, List<RoomInfo> corridors)
{
    int groupId = 0;
    List<RoomGroup> groups = [];
    HashSet<ElementId> corridorIds = [.. corridors.Select(c => c.Room.Id)];

    // ✅ Специальная обработка для связанных через коридоры помещений
    foreach (RoomInfo node in graph.Values)
    {
        if (node.GroupId == -1 && !corridorIds.Contains(node.Room.Id))
        {
            RoomGroup group = new() { GroupId = groupId++, Centroid = XYZ.Zero };
            node.GroupId = group.GroupId;
            Queue<RoomInfo> queue = new();
            queue.Enqueue(node);

            while (queue.Count > 0)
            {
                RoomInfo current = queue.Dequeue();
                group.Rooms.Add(current);

                foreach (RoomInfo neighbor in current.Neighbors)
                {
                    // ✅ Учитываем связи через коридоры
                    bool isCorridorNeighbor = corridorIds.Contains(neighbor.Room.Id);
                    bool isDirectNeighbor = neighbor.GroupId == -1 && !corridorIds.Contains(neighbor.Room.Id);
                    
                    if (isDirectNeighbor)
                    {
                        neighbor.GroupId = group.GroupId;
                        queue.Enqueue(neighbor);
                    }
                    // ✅ Если через коридор достижимы другие помещения
                    else if (isCorridorNeighbor)
                    {
                        // Находим все помещения, доступные через этот коридор
                        var reachableThroughCorridor = FindReachableRooms(neighbor, current, graph, corridorIds);
                        foreach (var reachableRoom in reachableThroughCorridor)
                        {
                            if (reachableRoom.GroupId == -1)
                            {
                                reachableRoom.GroupId = group.GroupId;
                                queue.Enqueue(reachableRoom);
                            }
                        }
                    }
                }
            }

            group.Centroid = CalculateCentroid(group.Rooms);
            groups.Add(group);
        }
    }

    // ...
}

private static List<RoomInfo> FindReachableRooms(RoomInfo corridor, RoomInfo fromRoom, 
    Dictionary<ElementId, RoomInfo> graph, HashSet<ElementId> corridorIds)
{
    var reachable = new List<RoomInfo>();
    
    foreach (var neighbor in corridor.Neighbors)
    {
        if (neighbor.GroupId == -1 && !corridorIds.Contains(neighbor.Room.Id))
        {
            // Проверяем, что помещение связано с исходным через коридор
            if (IsConnectedThroughCorridor(fromRoom, corridor, neighbor))
            {
                reachable.Add(neighbor);
            }
        }
    }
    
    return reachable;
}
```

## Дополнительные улучшения

### 1. Конфигурация пороговых значений

```csharp
public class GroupingConfiguration
{
    public double CorridorConnectivityThreshold { get; set; } = 0.7;
    public bool IncludeCorridorConnectivity { get; set; } = true;
    public int MaxRoomsInGroup { get; set; } = 50;
}
```

### 2. Логирование для отладки

```csharp
public static Dictionary<ElementId, RoomInfo> BuildGraph(IList<Room> rooms, List<DoorInfo> doors)
{
    // ...
    
    BuildConnections(graph, doors);
    
    // Логируем статистику связей
    var totalConnections = graph.Values.Sum(r => r.Neighbors.Count);
    var avgConnections = totalConnections / (double)graph.Count;
    
    Logger.LogInformation($"Graph built: {graph.Count} rooms, {totalConnections} connections, {avgConnections:F2} avg connections per room");
    
    return graph;
}
```

### 3. Валидация связности

```csharp
private static bool ValidateGraphConnectivity(Dictionary<ElementId, RoomInfo> graph)
{
    var disconnectedRooms = graph.Values.Where(r => r.Neighbors.Count == 0).ToList();
    
    if (disconnectedRooms.Count > 0)
    {
        Logger.LogWarning($"Found {disconnectedRooms.Count} rooms without connections: {string.Join(", ", disconnectedRooms.Select(r => r.Room.Name))}");
        return false;
    }
    
    return true;
}
```

## Ожидаемые результаты после исправления

1. **Корректная группировка:** Помещения квартиры будут группироваться вместе
2. **Правильная классификация:** Большинство групп будут классифицироваться как "Residential"
3. **Логичная нумерация:** Квартиры будут иметь последовательные номера
4. **Влияние коридоров:** Коридоры будут правильно влиять на связность между помещениями
5. **Отладка:** Возможность анализа и исправления проблем с группировкой

Это исправление **критически важно** для правильной работы всего алгоритма анализа зданий.