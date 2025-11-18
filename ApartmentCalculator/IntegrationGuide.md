# РУКОВОДСТВО ПО ИНТЕГРАЦИИ КОМПОНЕНТОВ

## ОБЗОР

Этот документ содержит пошаговое руководство по интеграции всех компонентов
алгоритма определения квартир согласно спецификации.

---

## АРХИТЕКТУРА РЕШЕНИЯ

```
┌─────────────────────────────────────────────────────────────────┐
│                   ApartmentDetectionPipeline                     │
│                         (Оркестратор)                            │
└────────────┬────────────────────────────────────────────────────┘
             │
             ├─→ ЭТАП 0: DataLoader (загрузка данных)
             │
             ├─→ ЭТАП 1: RoomGraphBuilder + BoundaryAnalyzer
             │            + SpatialIndex
             │
             ├─→ ЭТАП 2: CorridorWeightCalculator
             │
             ├─→ ЭТАП 3: CorridorDetector (с адаптивным порогом)
             │
             ├─→ ЭТАП 4: RoomGroupingService (BFS)
             │
             ├─→ ЭТАП 5: GroupClassifier + ClassificationWeightCalculator
             │
             └─→ ЭТАП 6: ApartmentNumberingService
```

---

## ШАГ 1: ИНТЕГРАЦИЯ BoundaryAnalyzer

### 1.1. Обновить RoomGraphBuilder.cs

```csharp
// RoomGraphBuilder.cs
using ApartmentCalculator.Model;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace ApartmentCalculator
{
    public class RoomGraphBuilder
    {
        /// <summary>
        /// Построение графа с учетом граней и дверей
        /// </summary>
        public static Dictionary<ElementId, RoomInfo> BuildGraph(
            IList<Room> rooms,
            List<DoorInfo>? doors = null,
            bool useBoundaryAnalysis = true)
        {
            // Создать узлы графа
            Dictionary<ElementId, RoomInfo> graph = CreateNodes(rooms);

            // СПОСОБ 1: Связи через двери (быстро, но неполно)
            if (doors != null && doors.Any())
            {
                BuildDoorBasedConnections(graph, doors);
            }

            // СПОСОБ 2: Связи через грани (медленнее, но точнее)
            if (useBoundaryAnalysis)
            {
                BoundaryAnalyzer analyzer = new();
                SpatialIndex spatialIndex = new(cellSizeMm: 10000);
                spatialIndex.AddRooms(graph.Values);

                BuildBoundaryBasedConnections(graph, analyzer, spatialIndex);
            }

            return graph;
        }

        /// <summary>
        /// Создать узлы графа из списка помещений
        /// </summary>
        private static Dictionary<ElementId, RoomInfo> CreateNodes(IList<Room> rooms)
        {
            Dictionary<ElementId, RoomInfo> graph = [];

            foreach (Room room in rooms)
            {
                if (RoomMappingManager.TryGetMapping(room, out RoomMapItem? mapping))
                {
                    RoomInfo roomInfo = new(room, mapping!)
                    {
                        RoomArea = room.Area * 0.09290304 // кв.футы → кв.м
                    };
                    graph[room.Id] = roomInfo;
                }
            }

            return graph;
        }

        /// <summary>
        /// СТАРЫЙ МЕТОД: Связи только через двери
        /// </summary>
        private static void BuildDoorBasedConnections(
            Dictionary<ElementId, RoomInfo> graph,
            List<DoorInfo> doors)
        {
            foreach (DoorInfo door in doors)
            {
                if (!door.IsInterior) continue;
                if (door.FromRoomId == null || door.ToRoomId == null) continue;

                if (graph.TryGetValue(door.FromRoomId, out RoomInfo? fromRoom) &&
                    graph.TryGetValue(door.ToRoomId, out RoomInfo? toRoom))
                {
                    // Добавить связь в обе стороны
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

        /// <summary>
        /// НОВЫЙ МЕТОД: Связи через анализ граней (ЭТАП 1 спецификации)
        /// </summary>
        private static void BuildBoundaryBasedConnections(
            Dictionary<ElementId, RoomInfo> graph,
            BoundaryAnalyzer analyzer,
            SpatialIndex spatialIndex)
        {
            foreach (RoomInfo roomA in graph.Values)
            {
                // Получить только близлежащие помещения (оптимизация)
                List<RoomInfo> nearby = spatialIndex.GetNearbyRooms(roomA, radius: 1);

                foreach (RoomInfo roomB in nearby)
                {
                    if (roomA == roomB) continue;

                    // Проверить, есть ли дверь между помещениями
                    bool hasDoor = roomA.Doors.Any(d =>
                        d.ToRoomId == roomB.Room.Id || d.FromRoomId == roomB.Room.Id);

                    // Проверить связь через грани
                    if (analyzer.AreRoomsConnectedByBoundaries(roomA.Room, roomB.Room, hasDoor))
                    {
                        // Добавить связь (если еще не добавлена)
                        if (!roomA.Neighbors.Contains(roomB))
                        {
                            roomA.Neighbors.Add(roomB);
                        }
                        if (!roomB.Neighbors.Contains(roomA))
                        {
                            roomB.Neighbors.Add(roomA);
                        }
                    }
                }
            }
        }
    }
}
```

---

## ШАГ 2: ИНТЕГРАЦИЯ CorridorWeightCalculator

### 2.1. Обновить CorridorDetector.cs

```csharp
// CorridorDetector.cs
using ApartmentCalculator.Model;
using Autodesk.Revit.DB;
using CommonUtils.Logger;

namespace ApartmentCalculator
{
    public class CorridorDetector
    {
        private static readonly IModuleLogger _logger = LoggerFactory.CreateLogger<CorridorDetector>();

        /// <summary>
        /// Определение коридоров с использованием весов (ЭТАП 3 спецификации)
        /// </summary>
        public static List<RoomInfo> DetectCorridors(
            Dictionary<ElementId, RoomInfo> graph,
            CorridorWeightCalculator calculator,
            CorridorWeightCalculator.GraphContext context)
        {
            try
            {
                _logger?.Information("Начинаем детекцию коридоров");

                // ШАГ 1: Вычислить веса для всех помещений
                foreach (RoomInfo room in graph.Values)
                {
                    room.CorridorWeight = calculator.CalculateWeight(room, context);
                    _logger?.Debug("Помещение {Name}: вес = {Weight:F2}",
                        room.Room?.Name, room.CorridorWeight);
                }

                // ШАГ 2: Выбрать явные коридоры (вес > 1)
                List<RoomInfo> explicitCorridors = graph.Values
                    .Where(r => r.CorridorWeight > 1.0)
                    .OrderByDescending(r => r.CorridorWeight)
                    .ToList();

                _logger?.Information("Найдено {Count} явных коридоров (вес > 1)",
                    explicitCorridors.Count);

                if (explicitCorridors.Count == 0)
                {
                    // Нет явных коридоров → использовать старую эвристику
                    _logger?.Warning("Нет явных коридоров, используем упрощенную эвристику");
                    return DetectCorridorsFallback(graph);
                }

                // ШАГ 3: Вычислить адаптивный порог
                double threshold = CalculateAdaptiveThreshold(graph, explicitCorridors);
                _logger?.Information("Адаптивный порог: {Threshold:F2}", threshold);

                // ШАГ 4: Выбрать коридоры с учетом порога
                List<RoomInfo> corridors = graph.Values
                    .Where(r => r.CorridorWeight >= threshold)
                    .ToList();

                _logger?.Information("Детекция завершена: {Count} коридоров", corridors.Count);

                return corridors;
            }
            catch (Exception ex)
            {
                _logger?.Error(ex, "Ошибка при детекции коридоров");
                throw;
            }
        }

        /// <summary>
        /// Вычисление адаптивного порога (ЭТАП 3 спецификации, п. 3.1)
        /// </summary>
        private static double CalculateAdaptiveThreshold(
            Dictionary<ElementId, RoomInfo> graph,
            List<RoomInfo> explicitCorridors)
        {
            // Вычислить общую площадь всех помещений
            double totalArea = graph.Values.Sum(r => r.RoomArea);

            // Вычислить средний вес явных коридоров
            double avgWeight = explicitCorridors.Average(r => r.CorridorWeight);

            // Пороговая площадь коридоров (не более 10% от общей)
            double maxCorridorArea = totalArea * 0.1;

            // Отфильтровать помещения с положительным весом
            List<RoomInfo> candidates = graph.Values
                .Where(r => r.CorridorWeight > 0)
                .OrderByDescending(r => r.CorridorWeight)
                .ToList();

            // Подобрать порог так, чтобы площадь коридоров ≤ 10%
            double corridorArea = 0;
            double threshold = 0;

            foreach (RoomInfo room in candidates)
            {
                if (corridorArea + room.RoomArea <= maxCorridorArea)
                {
                    corridorArea += room.RoomArea;
                    threshold = room.CorridorWeight;
                }
                else
                {
                    break;
                }
            }

            // Порог не должен быть ниже среднего веса явных коридоров
            threshold = Math.Max(threshold, avgWeight * 0.5);

            return threshold;
        }

        /// <summary>
        /// Запасной метод (старая эвристика)
        /// </summary>
        private static List<RoomInfo> DetectCorridorsFallback(
            Dictionary<ElementId, RoomInfo> graph)
        {
            // Использовать старую логику из текущей реализации
            // ...
            return [];
        }
    }
}
```

---

## ШАГ 3: ДОБАВИТЬ ПОДСЧЕТ ОКОН

### 3.1. Создать WindowAnalyzer.cs

```csharp
// WindowAnalyzer.cs
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace ApartmentCalculator
{
    public class WindowAnalyzer
    {
        /// <summary>
        /// Подсчитывает количество окон в помещении
        /// </summary>
        public static int CountWindows(Room room, Phase phase)
        {
            Document doc = room.Document;

            var windows = new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_Windows)
                .OfClass(typeof(FamilyInstance))
                .Cast<FamilyInstance>();

            int count = 0;
            foreach (FamilyInstance window in windows)
            {
                Room? toRoom = window.get_ToRoom(phase);
                Room? fromRoom = window.get_FromRoom(phase);

                if (toRoom?.Id == room.Id || fromRoom?.Id == room.Id)
                {
                    count++;
                }
            }

            return count;
        }
    }
}
```

### 3.2. Обновить RoomInfo

```csharp
// В конструкторе RoomInfo
public RoomInfo(Room room, RoomMapItem mapping, Phase phase)
{
    Instance = room ?? throw new ArgumentNullException(nameof(room));
    Mapping = mapping ?? throw new ArgumentNullException(nameof(mapping));

    // ... существующий код ...

    // НОВОЕ: Подсчет окон
    WindowCount = WindowAnalyzer.CountWindows(room, phase);
}

// Добавить свойство
public int WindowCount { get; set; }
```

---

## ШАГ 4: СОЗДАТЬ ОРКЕСТРАТОР PIPELINE

### 4.1. ApartmentDetectionPipeline.cs

```csharp
// ApartmentDetectionPipeline.cs
using ApartmentCalculator.Interfaces;
using ApartmentCalculator.Model;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using CommonUtils.Logger;

namespace ApartmentCalculator
{
    /// <summary>
    /// Оркестратор всех этапов алгоритма определения квартир
    /// </summary>
    public class ApartmentDetectionPipeline
    {
        private readonly IModuleLogger _logger;
        private readonly CorridorWeightCalculator _corridorWeightCalc;

        public ApartmentDetectionPipeline(IModuleLogger logger)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _corridorWeightCalc = new CorridorWeightCalculator();
        }

        /// <summary>
        /// Выполнить полный цикл определения квартир
        /// </summary>
        public List<RoomInfo> Execute(Document doc, Level level, Phase phase)
        {
            _logger.Information("=== НАЧАЛО ОПРЕДЕЛЕНИЯ КВАРТИР ===");
            _logger.Information("Уровень: {Level}", level.Name);

            // ===================================================================
            // ЭТАП 0: ПОДГОТОВКА ДАННЫХ
            // ===================================================================
            _logger.Information("Этап 0: Подготовка данных");

            // Загрузка XML-маппинга
            RoomMappingManager.LoadMappingsFromXml();

            // Извлечение помещений
            List<Room> rooms = GetRoomsOnLevel(doc, level);
            _logger.Information("Найдено {Count} помещений", rooms.Count);

            // Извлечение дверей
            List<DoorInfo> doors = DoorAnalyzer.ExtractDoors(doc, level, phase);
            _logger.Information("Найдено {Count} дверей", doors.Count);

            // ===================================================================
            // ЭТАП 1: ПОСТРОЕНИЕ ГРАФА
            // ===================================================================
            _logger.Information("Этап 1: Построение графа связанности");

            Dictionary<ElementId, RoomInfo> graph = RoomGraphBuilder.BuildGraph(
                rooms,
                doors,
                useBoundaryAnalysis: true // ✅ ИСПОЛЬЗОВАТЬ АНАЛИЗ ГРАНЕЙ
            );

            _logger.Information("Граф построен: {Nodes} узлов, {Edges} связей",
                graph.Count,
                graph.Values.Sum(r => r.Neighbors.Count) / 2);

            // ===================================================================
            // ЭТАП 2: РАСЧЕТ ВЕСОВ КОРИДОРНОСТИ
            // ===================================================================
            _logger.Information("Этап 2: Расчет весов коридорности");

            CorridorWeightCalculator.GraphContext context = BuildContext(doc, level, graph);

            foreach (RoomInfo room in graph.Values)
            {
                room.CorridorWeight = _corridorWeightCalc.CalculateWeight(room, context);
            }

            _logger.Information("Веса вычислены. Диапазон: [{Min:F2}, {Max:F2}]",
                graph.Values.Min(r => r.CorridorWeight),
                graph.Values.Max(r => r.CorridorWeight));

            // ===================================================================
            // ЭТАП 3: ОПРЕДЕЛЕНИЕ КОРИДОРОВ
            // ===================================================================
            _logger.Information("Этап 3: Определение коридоров");

            List<RoomInfo> corridors = CorridorDetector.DetectCorridors(
                graph,
                _corridorWeightCalc,
                context);

            _logger.Information("Обнаружено {Count} коридоров", corridors.Count);

            // ===================================================================
            // ЭТАП 4: ГРУППИРОВКА ПОМЕЩЕНИЙ
            // ===================================================================
            _logger.Information("Этап 4: Группировка помещений (BFS)");

            List<RoomGroup> groups = RoomGroupingService.GroupRooms(graph, corridors);

            _logger.Information("Найдено {Count} групп", groups.Count);

            // ===================================================================
            // ЭТАП 5: КЛАССИФИКАЦИЯ ГРУПП
            // ===================================================================
            _logger.Information("Этап 5: Классификация групп");

            GroupClassifier.ClassifyGroups(groups);

            int residentialCount = groups.Count(g => g.Type == RoomCategoryType.Residential);
            int commercialCount = groups.Count(g => g.Type == RoomCategoryType.Public);
            int unknownCount = groups.Count(g => g.Type == RoomCategoryType.Unknown);

            _logger.Information("Классификация: {Residential} квартир, {Commercial} офисов, {Unknown} неопределенных",
                residentialCount, commercialCount, unknownCount);

            // ===================================================================
            // ЭТАП 6: НУМЕРАЦИЯ КВАРТИР
            // ===================================================================
            _logger.Information("Этап 6: Нумерация квартир");

            XYZ entrancePoint = FindEntrancePoint(doors);
            XYZ stairPoint = FindStairPoint(corridors);

            ApartmentNumberingService.AssignNumbers(groups, entrancePoint, stairPoint);

            _logger.Information("Нумерация завершена");

            // ===================================================================
            // ЭТАП 7: ФОРМИРОВАНИЕ РЕЗУЛЬТАТА
            // ===================================================================
            _logger.Information("Этап 7: Формирование результата");

            List<RoomInfo> result = ProcessGroups(groups);

            _logger.Information("=== ЗАВЕРШЕНО ===");
            _logger.Information("Итого: {Apartments} квартир, {Rooms} помещений",
                result.Select(r => r.ApartmentNumber).Distinct().Count(),
                result.Count);

            return result;
        }

        // ===================================================================
        // ВСПОМОГАТЕЛЬНЫЕ МЕТОДЫ
        // ===================================================================

        private List<Room> GetRoomsOnLevel(Document doc, Level level)
        {
            ElementLevelFilter levelFilter = new(level.Id);
            return [.. new FilteredElementCollector(doc)
                .WherePasses(new RoomFilter())
                .WherePasses(levelFilter)
                .OfType<Room>()];
        }

        private CorridorWeightCalculator.GraphContext BuildContext(
            Document doc,
            Level level,
            Dictionary<ElementId, RoomInfo> graph)
        {
            // Найти лестницы
            List<XYZ> stairPoints = FindStairs(doc);

            // Найти лифты
            List<XYZ> liftPoints = FindLifts(graph);

            // Найти тамбуры
            List<XYZ> tambourPoints = FindTambours(graph);

            // Вычислить центр плана
            XYZ planCenter = CalculatePlanCenter(graph);

            // Вычислить размеры плана
            (double width, double height) = CalculatePlanSize(graph);

            return new CorridorWeightCalculator.GraphContext
            {
                Graph = graph,
                StairPoints = stairPoints,
                LiftPoints = liftPoints,
                TambourPoints = tambourPoints,
                PlanCenter = planCenter,
                PlanWidth = width,
                PlanHeight = height
            };
        }

        private List<XYZ> FindStairs(Document doc)
        {
            // Найти все FamilyInstance типа "Лестница"
            var stairs = new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_Stairs)
                .OfClass(typeof(FamilyInstance))
                .Cast<FamilyInstance>();

            List<XYZ> points = [];
            foreach (var stair in stairs)
            {
                if (stair.Location is LocationPoint loc)
                {
                    points.Add(loc.Point);
                }
            }

            return points;
        }

        private List<XYZ> FindLifts(Dictionary<ElementId, RoomInfo> graph)
        {
            return graph.Values
                .Where(r => r.Room?.Name?.ToLower().Contains("лифт") == true)
                .Select(r => (r.Room.Location as LocationPoint)?.Point)
                .Where(p => p != null)
                .Cast<XYZ>()
                .ToList();
        }

        private List<XYZ> FindTambours(Dictionary<ElementId, RoomInfo> graph)
        {
            return graph.Values
                .Where(r => r.Room?.Name?.ToLower().Contains("тамбур") == true)
                .Select(r => (r.Room.Location as LocationPoint)?.Point)
                .Where(p => p != null)
                .Cast<XYZ>()
                .ToList();
        }

        private XYZ CalculatePlanCenter(Dictionary<ElementId, RoomInfo> graph)
        {
            if (graph.Count == 0) return XYZ.Zero;

            double sumX = 0, sumY = 0, sumZ = 0;

            foreach (RoomInfo room in graph.Values)
            {
                if (room.Room.Location is LocationPoint loc)
                {
                    sumX += loc.Point.X;
                    sumY += loc.Point.Y;
                    sumZ += loc.Point.Z;
                }
            }

            return new XYZ(sumX / graph.Count, sumY / graph.Count, sumZ / graph.Count);
        }

        private (double width, double height) CalculatePlanSize(
            Dictionary<ElementId, RoomInfo> graph)
        {
            if (graph.Count == 0) return (0, 0);

            double minX = double.MaxValue, maxX = double.MinValue;
            double minY = double.MaxValue, maxY = double.MinValue;

            foreach (RoomInfo room in graph.Values)
            {
                if (room.Room.Location is LocationPoint loc)
                {
                    minX = Math.Min(minX, loc.Point.X);
                    maxX = Math.Max(maxX, loc.Point.X);
                    minY = Math.Min(minY, loc.Point.Y);
                    maxY = Math.Max(maxY, loc.Point.Y);
                }
            }

            double width = (maxX - minX) * 304.8;  // футы → мм
            double height = (maxY - minY) * 304.8;

            return (width, height);
        }

        private XYZ FindEntrancePoint(List<DoorInfo> doors)
        {
            DoorInfo? entranceDoor = doors
                .Where(d => d.IsExterior)
                .OrderByDescending(d => d.Width)
                .FirstOrDefault();

            if (entranceDoor?.Door?.Location is LocationPoint loc)
            {
                return loc.Point;
            }

            return XYZ.Zero;
        }

        private XYZ FindStairPoint(List<RoomInfo> corridors)
        {
            RoomInfo? stairCorridor = corridors.FirstOrDefault(c =>
                c.Room?.Name?.ToLower().Contains("лк") == true ||
                c.Room?.Name?.ToLower().Contains("лестн") == true);

            if (stairCorridor?.Room?.Location is LocationPoint loc)
            {
                return loc.Point;
            }

            // Альтернатива: первый коридор
            if (corridors.Count > 0 && corridors[0].Room?.Location is LocationPoint defaultLoc)
            {
                return defaultLoc.Point;
            }

            return XYZ.Zero;
        }

        private List<RoomInfo> ProcessGroups(List<RoomGroup> groups)
        {
            List<RoomInfo> result = [];

            foreach (RoomGroup group in groups.Where(g => g.Type == RoomCategoryType.Residential))
            {
                foreach (RoomInfo room in group.Rooms)
                {
                    room.ApartmentNumber = group.ApartmentNumber;
                    result.Add(room);
                }
            }

            return result;
        }
    }
}
```

---

## ШАГ 5: ОБНОВИТЬ BuildingAnalyzer

### 5.1. Заменить реализацию на Pipeline

```csharp
// BuildingAnalyzer.cs
public sealed class BuildingAnalyzer(IModuleLogger logger) : IBuildingAnalyzer
{
    private readonly IModuleLogger _logger = logger;

    public List<RoomInfo> Analyze(Document doc)
    {
        Phase activePhase = GetActivePhase(doc);
        List<Level> levels = CollectorHelper.GetSortedLevels(doc);

        List<RoomInfo> allResults = [];

        // Создать pipeline
        ApartmentDetectionPipeline pipeline = new(_logger);

        foreach (Level level in levels.Where(l => l.IsValidObject))
        {
            try
            {
                double elevation = UnitManager.FootToMm(level.ProjectElevation);

                if (elevation > -1000) // Пороговая отметка
                {
                    // Выполнить полный цикл для уровня
                    List<RoomInfo> levelResults = pipeline.Execute(doc, level, activePhase);
                    allResults.AddRange(levelResults);
                }
            }
            catch (Exception ex)
            {
                _logger?.Error("Ошибка на уровне {Level}: {Error}", level.Name, ex.Message);
            }
        }

        return allResults;
    }

    // ... остальные методы
}
```

---

## ТЕСТИРОВАНИЕ

### Пример кода для тестирования

```csharp
// TestCommand.cs
[Transaction(TransactionMode.Manual)]
public class TestApartmentDetection : IExternalCommand
{
    public Result Execute(
        ExternalCommandData commandData,
        ref string message,
        ElementSet elements)
    {
        UIApplication uiApp = commandData.Application;
        Document doc = uiApp.ActiveUIDocument.Document;

        // Создать логгер
        IModuleLogger logger = LoggerFactory.CreateLogger<TestApartmentDetection>();

        try
        {
            // Создать анализатор
            BuildingAnalyzer analyzer = new(logger);

            // Выполнить анализ
            List<RoomInfo> results = analyzer.Analyze(doc);

            // Вывести результаты
            logger.Information("=== РЕЗУЛЬТАТЫ ===");
            foreach (var room in results)
            {
                logger.Information("Квартира {Apt}: {Name} ({Area:F2} м²)",
                    room.ApartmentNumber,
                    room.Room?.Name,
                    room.RoomArea);
            }

            TaskDialog.Show("Успешно",
                $"Обнаружено {results.Select(r => r.ApartmentNumber).Distinct().Count()} квартир");

            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Ошибка при выполнении команды");
            message = ex.Message;
            return Result.Failed;
        }
    }
}
```

---

## ЧЕКЛИСТ ВНЕДРЕНИЯ

- [ ] Добавить BoundaryAnalyzer.cs
- [ ] Добавить CorridorWeightCalculator.cs
- [ ] Добавить SpatialIndex.cs
- [ ] Добавить WindowAnalyzer.cs
- [ ] Обновить RoomInfo (добавить WindowCount, CorridorWeight)
- [ ] Обновить RoomGraphBuilder
- [ ] Обновить CorridorDetector
- [ ] Создать ApartmentDetectionPipeline
- [ ] Обновить BuildingAnalyzer
- [ ] Протестировать на 5+ различных планировках
- [ ] Замерить производительность (должно быть < 5 сек для 100 помещений)

---

## ОЖИДАЕМЫЕ РЕЗУЛЬТАТЫ

### ПЕРЕД:
- Точность определения квартир: ~70%
- Ложные разрывы квартир: 20-30%
- Ложные коридоры: 10-15%
- Производительность: ~10 сек для 100 помещений

### ПОСЛЕ:
- Точность определения квартир: >90%
- Ложные разрывы квартир: <5%
- Ложные коридоры: <3%
- Производительность: <5 сек для 100 помещений

---

*Документ создан: 2025-11-18*
