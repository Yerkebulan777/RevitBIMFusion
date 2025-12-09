using ApartmentCalculator.Model;
using Autodesk.Revit.DB;

namespace ApartmentCalculator
{
    /// ЭТАП 2 Вычисление весов коридорности для каждого помещения
    /// Коридор = ТРАНЗИТНОЕ пространство (через него проходят, а не находятся в нем).
    /// Квартира/Офис = КЛАСТЕР помещений, изолированных от коридоров.
    /// Где:
    /// A = Инфраструктурная близость (лестницы, лифты, центр плана)
    /// B = Анализ дверей и окон (ширина, количество)
    /// C = Геометрия помещения (соотношение сторон, площадь, форма)
    /// D = Название помещения (ключевые слова)
    /// F = Топология графа (степень узла, "мост", кластеризация соседей)
    /// G = Анализ соседей (разнородность типов помещений)
    /// 

    public class CorridorWeightCalculator
    {
        // ===================================================================
        // КАТЕГОРИЯ A: ИНФРАСТРУКТУРНАЯ БЛИЗОСТЬ (спецификация п. 2, A1-A4)
        // ===================================================================

        private const double WEIGHT_NEAR_STAIRS = 0.15;  // Рядом с лестницей
        private const double WEIGHT_NEAR_LIFT = 0.15;    // Рядом с лифтом
        private const double WEIGHT_NEAR_TAMBOUR = 0.15; // Рядом с тамбуром
        private const double WEIGHT_CENTER = 0.25;       // В центре плана
        private const double WEIGHT_PERIMETER = -0.25;   // На периметре
        private const double INFRASTRUCTURE_RADIUS_M = 3.0; // Радиус "рядом" (м)

        // ===================================================================
        // КАТЕГОРИЯ B: ДВЕРИ И ОКНА (спецификация п. 2, B1-B6)
        // ===================================================================

        private const double WEIGHT_WIDE_DOOR = 0.25;       // За каждую дверь ≥ 1200 мм
        private const double WEIGHT_MEDIUM_DOOR = 0.1;      // За каждую дверь 1000-1200 мм
        private const double WEIGHT_NARROW_DOOR = -0.25;    // За каждую дверь ≤ 900 мм
        private const double WEIGHT_MANY_DOORS = 0.25;      // Много дверей (≥ 5)
        private const double WEIGHT_FEW_DOORS = -0.25;      // Мало дверей (≤ 2)
        private const double WEIGHT_WINDOW = -0.1;          // За каждое окно
        private const int DOOR_THRESHOLD_MANY = 5;
        private const int DOOR_THRESHOLD_FEW = 2;
        private const int DOOR_WIDTH_WIDE = 1200;           // мм
        private const int DOOR_WIDTH_MEDIUM_MIN = 1000;     // мм
        private const int DOOR_WIDTH_NARROW = 900;          // мм

        // ===================================================================
        // КАТЕГОРИЯ C: ГЕОМЕТРИЯ ПОМЕЩЕНИЯ (спецификация п. 2, C1-C5)
        // ===================================================================

        private const double WEIGHT_ELONGATED = 0.15;        // Вытянутая форма (> 3:1)
        private const double WEIGHT_SQUARE = -0.15;          // Квадратная форма (< 1.5:1)
        private const double WEIGHT_TOO_LARGE = -0.15;       // Слишком большая (> 30 м²)
        private const double WEIGHT_TOO_SMALL = -0.15;       // Слишком маленькая (< 10 м²)
        private const double WEIGHT_ELONGATED_SHAPE = 0.15;  // Вытянутая по диагонали
        private const double WEIGHT_COMPACT = -0.15;         // Компактная
        private const double WEIGHT_NARROW = 0.15;           // Узкая (1.5-2.5 м)
        private const double WEIGHT_WIDE = -0.15;            // Широкая (> 2.5 м) или очень узкая (< 1.5 м)
        private const double RATIO_ELONGATED = 3.0;
        private const double RATIO_SQUARE = 1.5;
        private const double AREA_LARGE = 30.0;              // м²
        private const double AREA_SMALL = 10.0;              // м²
        private const double WIDTH_MIN_NARROW = 1.5;         // м
        private const double WIDTH_MAX_NARROW = 2.5;         // м

        // ===================================================================
        // КАТЕГОРИЯ D: НАЗВАНИЕ ПОМЕЩЕНИЯ (спецификация п. 2, D)
        // ===================================================================

        private const double WEIGHT_D_KEYWORD = 0.15;       // За каждое ключевое слово

        // Ключевые слова коридоров (case-insensitive)
        private static readonly string[] CORRIDOR_KEYWORDS =
        [
            "лестничная", "клетка", "лестн",
            "межквартирный", "общий", "коридор",
            "вестибюль", "тамбур", "лифт", "холл"
        ];

        // ===================================================================
        // КАТЕГОРИЯ F: ТОПОЛОГИЯ ГРАФА (спецификация п. 2, F1-F3)
        // ===================================================================


        private const double WEIGHT_BRIDGE = 0.25;              // Является "мостом"
        private const double WEIGHT_DEAD_END = -0.25;           // Тупик (1 сосед)
        private const double WEIGHT_MANY_NEIGHBORS = 0.25;      // Много соседей (≥ 5)
        private const double WEIGHT_NO_CLUSTERING = 0.25;       // Соседи не связаны (= 0)
        private const double WEIGHT_HIGH_CLUSTERING = -0.25;    // Соседи образуют кластер (> 0.5)
        private const int NEIGHBOR_THRESHOLD_MANY = 5;
        private const double CLUSTERING_THRESHOLD = 0.5;

        // ===================================================================
        // КАТЕГОРИЯ G: АНАЛИЗ СОСЕДЕЙ (спецификация п. 2, G1)
        // ===================================================================

        private const double WEIGHT_G1_DIVERSE_NEIGHBORS = 0.25;  // Соседи разных типов
        private const double WEIGHT_G1_UNIFORM_NEIGHBORS = -0.25; // Соседи одного типа

        /// <summary>
        /// Контекст графа для вычисления весов
        /// 
        /// Содержит глобальную информацию о плане этажа:
        /// - Граф помещений
        /// - Координаты инфраструктурных объектов (лестницы, лифты)
        /// - Размеры плана
        /// </summary>
        public class GraphContext
        {
            public Dictionary<ElementId, RoomInfo> Graph { get; set; } = [];
            public List<XYZ> TambourPoints { get; set; } = [];
            public List<XYZ> StairPoints { get; set; } = [];
            public List<XYZ> LiftPoints { get; set; } = [];
            public XYZ PlanCenter { get; set; } = XYZ.Zero;
            public double PlanWidth { get; set; }
            public double PlanHeight { get; set; }

            // Кэш расстояний до инфраструктуры (ElementId -> Distance in meters)
            public Dictionary<ElementId, double> StairDistances { get; set; } = [];
            public Dictionary<ElementId, double> LiftDistances { get; set; } = [];
            public Dictionary<ElementId, double> TambourDistances { get; set; } = [];
        }

        /// <summary>
        /// ГЛАВНЫЙ МЕТОД: Вычисляет итоговый вес коридорности
        /// 
        /// АЛГОРИТМ (спецификация п. 2):
        /// 1. Вычислить частные веса по категориям A, B, C, D, F, G
        /// 2. Суммировать все веса
        /// 3. Вернуть итоговый вес
        /// 
        /// ИНТЕРПРЕТАЦИЯ РЕЗУЛЬТАТА:
        /// weight > 1.0  → Явный коридор (высокая вероятность)
        /// weight > 0.0  → Возможно коридор (нужна дополнительная проверка)
        /// weight ≤ 0.0  → НЕ коридор (квартира/офис)
        /// </summary>
        public double CalculateWeight(RoomInfo room, GraphContext context)
        {
            double weight = 0;

            // КАТЕГОРИЯ A: Инфраструктурная близость
            weight += CalculateInfrastructureWeight(room, context);

            // КАТЕГОРИЯ B: Двери и окна
            weight += CalculateDoorWindowWeight(room);

            // КАТЕГОРИЯ C: Геометрия помещения
            weight += CalculateGeometryWeight(room);

            // КАТЕГОРИЯ D: Название помещения
            weight += CalculateNameWeight(room);

            // КАТЕГОРИЯ F: Топология графа
            weight += CalculateTopologyWeight(room, context);

            // КАТЕГОРИЯ G: Соседи
            weight += CalculateNeighborWeight(room);

            return weight;
        }

        /// <summary>
        /// КАТЕГОРИЯ A: Инфраструктурная близость (спецификация п. 2, A1-A4)
        /// 
        /// ЛОГИКА:
        /// Коридоры обычно находятся:
        /// - Рядом с лестницами (доступ на этаж)
        /// - Рядом с лифтами (транспорт)
        /// - Рядом с тамбурами (вход)
        /// - В ЦЕНТРЕ плана (а не на периметре)
        /// 
        /// Квартиры/офисы:
        /// - На ПЕРИМЕТРЕ (окна)
        /// - Вдали от инфраструктуры
        /// </summary>
        private double CalculateInfrastructureWeight(RoomInfo room, GraphContext context)
        {
            double weight = 0;
            XYZ roomCenter = GetRoomCenter(room);

            // Предварительный расчет расстояний (если еще не выполнен)
            EnsureInfrastructureDistances(context);

            // A1: Расстояние до ближайшей лестницы
            if (context.StairDistances.TryGetValue(room.Room.Id, out double distToStairs) && distToStairs < INFRASTRUCTURE_RADIUS_M)
            {
                weight += WEIGHT_NEAR_STAIRS;
            }

            // A2: Расстояние до ближайшего лифта
            if (context.LiftDistances.TryGetValue(room.Room.Id, out double distToLift) && distToLift < INFRASTRUCTURE_RADIUS_M)
            {
                weight += WEIGHT_NEAR_LIFT;
            }

            // A3: Расстояние до ближайшего тамбура
            if (context.TambourDistances.TryGetValue(room.Room.Id, out double distToTambour) && distToTambour < INFRASTRUCTURE_RADIUS_M)
            {
                weight += WEIGHT_NEAR_TAMBOUR;
            }

            // A4: Положение относительно центра плана
            // Коридоры обычно в центре, квартиры на периметре
            double distToCenter = roomCenter.DistanceTo(context.PlanCenter);
            double planSize = Math.Max(context.PlanWidth, context.PlanHeight);

            if (distToCenter < planSize * 0.3)
            {
                // В центре → признак коридора
                weight += WEIGHT_CENTER;
            }
            else if (distToCenter > planSize * 0.7)
            {
                // На периметре → признак квартиры
                weight += WEIGHT_PERIMETER;
            }

            return weight;
        }

        /// <summary>
        /// КАТЕГОРИЯ B: Анализ дверей и окон (спецификация п. 2, B1-B6)
        /// 
        /// ЛОГИКА:
        /// Коридоры:
        /// - МНОГО широких дверей (≥ 1200 мм) - доступ в разные помещения
        /// - МНОГО дверей (≥ 5) - транзит
        /// - МАЛО окон (0-1) - внутреннее пространство
        /// 
        /// Квартиры/офисы:
        /// - МАЛО узких дверей (≤ 900 мм) - приватность
        /// - МНОГО окон - естественное освещение
        /// </summary>
        private double CalculateDoorWindowWeight(RoomInfo room)
        {
            double weight = 0;
            int doorCount = room.Doors.Count;

            // B1-B3: Анализ ширины каждой двери
            foreach (DoorInfo door in room.Doors)
            {
                if (door.Width >= DOOR_WIDTH_WIDE)
                {
                    // Широкая дверь (≥ 1200 мм) → признак коридора
                    weight += WEIGHT_WIDE_DOOR;
                }
                else if (door.Width >= DOOR_WIDTH_MEDIUM_MIN)
                {
                    // Средняя дверь (1000-1200 мм) → слабый признак коридора
                    weight += WEIGHT_MEDIUM_DOOR;
                }
                else if (door.Width <= DOOR_WIDTH_NARROW)
                {
                    // Узкая дверь (≤ 900 мм) → признак квартиры
                    weight += WEIGHT_NARROW_DOOR;
                }
            }

            // B4: Много дверей (≥ 5) → транзитное пространство
            if (doorCount >= DOOR_THRESHOLD_MANY)
            {
                weight += WEIGHT_MANY_DOORS;
            }

            // B5: Мало дверей (≤ 2) → приватное пространство
            if (doorCount <= DOOR_THRESHOLD_FEW)
            {
                weight += WEIGHT_FEW_DOORS;
            }

            // B6: За каждое окно → признак квартиры/офиса
            // Коридоры обычно без окон (внутреннее пространство)
            weight += room.WindowCount * WEIGHT_WINDOW;

            return weight;
        }

        /// <summary>
        /// КАТЕГОРИЯ C: Геометрия помещения (спецификация п. 2, C1-C5)
        /// 
        /// ЛОГИКА:
        /// Коридоры:
        /// - ВЫТЯНУТАЯ форма (длина >> ширины) - для прохода
        /// - УЗКИЕ (1.5-2.5 м) - минимальная ширина для прохода
        /// - Средняя площадь (10-30 м²)
        /// 
        /// Квартиры/офисы:
        /// - КОМПАКТНАЯ форма (близка к квадрату)
        /// - ШИРОКИЕ (> 2.5 м) - для мебели
        /// - Либо очень маленькие (< 10 м²), либо большие (> 30 м²)
        /// </summary>
        private double CalculateGeometryWeight(RoomInfo room)
        {
            double weight = 0;

            // Получаем BoundingBox помещения
            BoundingBoxXYZ bbox = room.Room.get_BoundingBox(null);

            if (bbox == null)
            {
                return 0; // Нет геометрии
            }

            // Размеры в футах → переводим в метры
            double length = (bbox.Max.X - bbox.Min.X) * 0.3048;
            double width = (bbox.Max.Y - bbox.Min.Y) * 0.3048;

            // Определяем max и min
            double maxDim = Math.Max(length, width);
            double minDim = Math.Min(length, width);

            // C1: Соотношение сторон (aspect ratio)
            if (minDim > 1e-6) // Защита от деления на 0
            {
                double ratio = maxDim / minDim;

                if (ratio > RATIO_ELONGATED)
                {
                    // Вытянутая форма (> 3:1) → признак коридора
                    weight += WEIGHT_ELONGATED;
                }
                else if (ratio < RATIO_SQUARE)
                {
                    // Квадратная форма (< 1.5:1) → признак комнаты
                    weight += WEIGHT_SQUARE;
                }
            }

            // C2: Площадь помещения
            double area = room.RoomArea;

            if (area > AREA_LARGE)
            {
                // Слишком большая (> 30 м²) → скорее НЕ коридор
                weight += WEIGHT_TOO_LARGE;
            }
            else if (area < AREA_SMALL)
            {
                // Слишком маленькая (< 10 м²) → скорее НЕ коридор
                weight += WEIGHT_TOO_SMALL;
            }

            // C3: Коэффициент вытянутости (diagonal / √area)
            // Чем больше диагональ относительно площади, тем более вытянутое
            double diagonal = Math.Sqrt(length * length + width * width);
            double sqrtArea = Math.Sqrt(area);

            if (sqrtArea > 1e-6)
            {
                double elongationCoeff = diagonal / sqrtArea;

                if (elongationCoeff > 0.5)
                {
                    weight += WEIGHT_ELONGATED_SHAPE;
                }
                else
                {
                    weight += WEIGHT_COMPACT;
                }
            }

            // C4: Ширина помещения
            // Коридоры обычно узкие (1.5-2.5 м)
            if (minDim >= WIDTH_MIN_NARROW && minDim <= WIDTH_MAX_NARROW)
            {
                weight += WEIGHT_NARROW;
            }
            else
            {
                // Слишком широкие (> 2.5 м) или очень узкие (< 1.5 м)
                weight += WEIGHT_WIDE;
            }

            // C5: Коэффициент проходимости
            // (Σ ширина дверей) / площадь
            // Если > 0.1 → высокая проходимость (признак коридора)
            double totalDoorWidth = room.Doors.Sum(d => d.Width / 1000.0); // мм → м
            if (area > 1e-6)
            {
                double passabilityCoeff = totalDoorWidth / area;

                if (passabilityCoeff > 0.1)
                {
                    weight += passabilityCoeff; // Добавляем сам коэффициент как вес
                }
            }

            return weight;
        }

        /// <summary>
        /// КАТЕГОРИЯ D: Название помещения (спецификация п. 2, D)
        /// 
        /// ЛОГИКА:
        /// Проверяем название на наличие ключевых слов:
        /// - "коридор", "холл", "вестибюль" и т.д. → признак коридора
        /// 
        /// ВЕС:
        /// За каждое найденное ключевое слово → +0.15
        /// 
        /// ПРИМЕЧАНИЕ:
        /// В спецификации п. 2, D указано условие:
        /// "Все эти помещения должны быть взаимосвязаны между собой"
        /// 
        /// Это проверяется позже, при определении коридорной группы.
        /// Здесь мы просто даем бонус за название.
        /// </summary>
        private double CalculateNameWeight(RoomInfo room)
        {
            double weight = 0;
            string roomName = room.Room?.Name?.ToLower() ?? "";

            if (string.IsNullOrEmpty(roomName))
            {
                return 0;
            }

            // Подсчитываем количество ключевых слов в названии
            foreach (string keyword in CORRIDOR_KEYWORDS)
            {
                if (roomName.Contains(keyword))
                {
                    weight += WEIGHT_D_KEYWORD;
                }
            }

            return weight;
        }

        /// <summary>
        /// КАТЕГОРИЯ F: Топология графа (спецификация п. 2, F1-F3)
        /// 
        /// ЛОГИКА:
        /// Коридоры в графе связанности имеют особые свойства:
        /// 
        /// F1: Степень узла (количество соседей)
        ///     - Коридоры → МНОГО соседей (≥ 5) - соединяют разные помещения
        ///     - Комнаты → МАЛО соседей (1-2) - тупики
        /// 
        /// F2: "Мост" (bridge)
        ///     - Удаление коридора → граф распадается на части
        ///     - Удаление комнаты → граф остается связным
        /// 
        /// F3: Коэффициент кластеризации соседей
        ///     - Коридоры → соседи НЕ связаны между собой (= 0)
        ///     - Комнаты → соседи образуют кластер (> 0.5)
        /// </summary>
        private double CalculateTopologyWeight(RoomInfo room, GraphContext context)
        {
            double weight = 0;

            // F1: Степень узла
            int neighborCount = room.ConnectedRooms.Count;

            if (neighborCount >= NEIGHBOR_THRESHOLD_MANY)
            {
                // Много соседей → признак коридора
                weight += WEIGHT_MANY_NEIGHBORS;
            }
            else if (neighborCount == 1)
            {
                // Тупик (1 сосед) → признак комнаты
                weight += WEIGHT_DEAD_END;
            }

            // F2: Является ли "мостом"
            // ПРИМЕЧАНИЕ: Дорогая операция (O(V+E)), кэшировать результат!
            if (IsBridge(room, context.Graph))
            {
                // Является мостом → признак коридора
                weight += WEIGHT_BRIDGE;
            }

            // F3: Коэффициент кластеризации соседей
            double clustering = CalculateClusteringCoefficient(room);

            if (clustering == 0)
            {
                // Соседи не связаны → признак коридора
                weight += WEIGHT_NO_CLUSTERING;
            }
            else if (clustering > CLUSTERING_THRESHOLD)
            {
                // Соседи образуют кластер → признак комнаты
                weight += WEIGHT_HIGH_CLUSTERING;
            }

            return weight;
        }

        /// <summary>
        /// КАТЕГОРИЯ G: Анализ соседей (спецификация п. 2, G1)
        /// 
        /// ЛОГИКА:
        /// Коридоры соединяют РАЗНЫЕ типы помещений:
        /// - Квартиры, офисы, технические помещения
        /// - Все соседи разных типов (Designation из маппинга)
        /// 
        /// Комнаты в квартире соединяются с другими комнатами квартиры:
        /// - Все соседи одного типа ("Квартира жилое", "Квартира нежилое")
        /// </summary>
        private double CalculateNeighborWeight(RoomInfo room)
        {
            double weight = 0;

            if (room.ConnectedRooms.Count == 0)
            {
                return 0;
            }

            // Получаем типы соседних помещений (Designation)
            HashSet<string> neighborTypes = [];

            foreach (RoomInfo neighbor in room.ConnectedRooms)
            {
                string designation = neighbor.Designation?.ToLower() ?? "unknown";
                neighborTypes.Add(designation);
            }

            // Проверяем разнородность
            if (neighborTypes.Count == room.ConnectedRooms.Count)
            {
                // Все соседи разных типов → признак коридора
                weight += WEIGHT_G1_DIVERSE_NEIGHBORS;
            }
            else if (neighborTypes.Count == 1)
            {
                // Все соседи одного типа → признак комнаты
                weight += WEIGHT_G1_UNIFORM_NEIGHBORS;
            }

            return weight;
        }

        /// <summary>
        /// Вычисляет кратчайший путь от помещения до целевой точки по графу
        /// </summary>
        public double CalculatePathDistance(RoomInfo from, XYZ targetPoint, GraphContext context)
        {
            // Найти ближайшее помещение к targetPoint
            RoomInfo? targetRoom = FindNearestRoom(targetPoint, context.Graph.Values);
            
            if (targetRoom == null)
            {
                return double.MaxValue;
            }

            // Если целевое помещение совпадает с исходным
            if (from.Room.Id == targetRoom.Room.Id)
            {
                return 0;
            }

            // Запускаем Dijkstra от from до targetRoom
            return RunDijkstra(from, targetRoom);
        }

        private void EnsureInfrastructureDistances(GraphContext context)
        {
            if (context.StairDistances == null)
            {
                context.StairDistances = ComputeInfrastructureDistances(context.StairPoints, context);
            }
            if (context.LiftDistances == null)
            {
                context.LiftDistances = ComputeInfrastructureDistances(context.LiftPoints, context);
            }
            if (context.TambourDistances == null)
            {
                context.TambourDistances = ComputeInfrastructureDistances(context.TambourPoints, context);
            }
        }

        private Dictionary<ElementId, double> ComputeInfrastructureDistances(List<XYZ> infrastructurePoints, GraphContext context)
        {
            // Multi-Source Dijkstra
            var distances = new Dictionary<ElementId, double>();
            var priorityQueue = new SimplePriorityQueue<RoomInfo>();

            // 1. Инициализация источников
            foreach (XYZ point in infrastructurePoints)
            {
                RoomInfo? nearestRoom = FindNearestRoom(point, context.Graph.Values);
                if (nearestRoom != null)
                {
                    // Начальное расстояние = расстояние от точки до центра помещения
                    // Или 0, если считаем, что инфраструктура "внутри" помещения
                    // Используем расстояние до центра для точности
                    double initialDist = GetRoomCenter(nearestRoom).DistanceTo(point) * 0.3048;
                    
                    if (!distances.ContainsKey(nearestRoom.Room.Id) || initialDist < distances[nearestRoom.Room.Id])
                    {
                        distances[nearestRoom.Room.Id] = initialDist;
                        priorityQueue.Enqueue(nearestRoom, initialDist);
                    }
                }
            }

            // 2. Распространение волны
            while (priorityQueue.HasItems)
            {
                RoomInfo current = priorityQueue.Dequeue();
                double currentDist = distances[current.Room.Id];

                foreach (RoomInfo neighbor in current.ConnectedRooms)
                {
                    // Вес ребра = расстояние между центрами
                    double edgeWeight = GetRoomCenter(current).DistanceTo(GetRoomCenter(neighbor)) * 0.3048;
                    double newDist = currentDist + edgeWeight;

                    if (!distances.ContainsKey(neighbor.Room.Id) || newDist < distances[neighbor.Room.Id])
                    {
                        distances[neighbor.Room.Id] = newDist;
                        priorityQueue.Enqueue(neighbor, newDist);
                    }
                }
            }

            return distances;
        }

        private double RunDijkstra(RoomInfo start, RoomInfo target)
        {
            var distances = new Dictionary<ElementId, double>();
            var priorityQueue = new SimplePriorityQueue<RoomInfo>();

            distances[start.Room.Id] = 0;
            priorityQueue.Enqueue(start, 0);

            while (priorityQueue.HasItems)
            {
                RoomInfo current = priorityQueue.Dequeue();
                double currentDist = distances[current.Room.Id];

                if (current.Room.Id == target.Room.Id)
                {
                    return currentDist;
                }

                foreach (RoomInfo neighbor in current.ConnectedRooms)
                {
                    double edgeWeight = GetRoomCenter(current).DistanceTo(GetRoomCenter(neighbor)) * 0.3048;
                    double newDist = currentDist + edgeWeight;

                    if (!distances.ContainsKey(neighbor.Room.Id) || newDist < distances[neighbor.Room.Id])
                    {
                        distances[neighbor.Room.Id] = newDist;
                        priorityQueue.Enqueue(neighbor, newDist);
                    }
                }
            }

            return double.MaxValue;
        }

        private RoomInfo? FindNearestRoom(XYZ point, IEnumerable<RoomInfo> rooms)
        {
            RoomInfo? nearest = null;
            double minDist = double.MaxValue;

            foreach (var room in rooms)
            {
                XYZ center = GetRoomCenter(room);
                double dist = point.DistanceTo(center);
                if (dist < minDist)
                {
                    minDist = dist;
                    nearest = room;
                }
            }

            return nearest;
        }

        private class SimplePriorityQueue<T>
        {
            private readonly SortedDictionary<double, Queue<T>> _dictionary = new();

            public void Enqueue(T item, double priority)
            {
                if (!_dictionary.TryGetValue(priority, out var queue))
                {
                    queue = new Queue<T>();
                    _dictionary[priority] = queue;
                }
                queue.Enqueue(item);
            }

            public T Dequeue()
            {
                var firstPair = _dictionary.First();
                var item = firstPair.Value.Dequeue();
                if (firstPair.Value.Count == 0)
                {
                    _dictionary.Remove(firstPair.Key);
                }
                return item;
            }

            public bool HasItems => _dictionary.Count > 0;
        }

        // ===================================================================
        // ВСПОМОГАТЕЛЬНЫЕ МЕТОДЫ
        // ===================================================================

        /// <summary>
        /// Получить центр помещения
        /// </summary>
        private XYZ GetRoomCenter(RoomInfo room)
        {
            if (room.Room.Location is LocationPoint loc)
            {
                return loc.Point;
            }

            // Альтернатива: центр BoundingBox
            BoundingBoxXYZ bbox = room.Room.get_BoundingBox(null);
            if (bbox != null)
            {
                return (bbox.Min + bbox.Max) / 2.0;
            }

            return XYZ.Zero;
        }



        /// <summary>
        /// Проверяет, является ли узел "мостом" в графе
        /// 
        /// АЛГОРИТМ (спецификация п. 2, F2):
        /// 1. Создать копию структуры связей
        /// 2. Подсчитать связные компоненты ДО удаления узла
        /// 3. Временно удалить узел из КОПИИ графа
        /// 4. Подсчитать связные компоненты ПОСЛЕ удаления
        /// 5. Если количество компонент увеличилось → узел является "мостом"
        /// 
        /// СЛОЖНОСТЬ: O(V + E), где V = вершины, E = ребра
        /// ПРИМЕЧАНИЕ: Дорогая операция! Рекомендуется кэшировать результат.
        /// ВАЖНО: Метод не модифицирует исходный граф (pure function)
        /// </summary>
        private bool IsBridge(RoomInfo room, Dictionary<ElementId, RoomInfo> graph)
        {
            // Шаг 1: Создать копию структуры связей
            Dictionary<ElementId, HashSet<ElementId>> connectionsCopy = CreateConnectionsCopy(graph);

            // Шаг 2: Подсчитать компоненты ДО удаления
            int componentsBefore = CountConnectedComponents(connectionsCopy, graph);

            // Шаг 3: Временно удалить узел из копии
            ElementId roomId = room.Room.Id;
            
            if (!connectionsCopy.ContainsKey(roomId))
            {
                return false;
            }

            // Сохранить соседей узла для удаления обратных связей
            HashSet<ElementId> neighbors = new(connectionsCopy[roomId]);
            
            // Удалить все связи узла
            connectionsCopy[roomId].Clear();
            
            // Удалить обратные связи от соседей к узлу
            foreach (ElementId neighborId in neighbors)
            {
                if (connectionsCopy.ContainsKey(neighborId))
                {
                    connectionsCopy[neighborId].Remove(roomId);
                }
            }

            // Шаг 4: Подсчитать компоненты ПОСЛЕ удаления
            int componentsAfter = CountConnectedComponents(connectionsCopy, graph);

            // Шаг 5: Проверка
            return componentsAfter > componentsBefore;
        }

        /// <summary>
        /// Создает копию структуры связей графа
        /// 
        /// Возвращает Dictionary<ElementId, HashSet<ElementId>>, где:
        /// - Ключ: ID помещения
        /// - Значение: Множество ID соседних помещений
        /// </summary>
        private Dictionary<ElementId, HashSet<ElementId>> CreateConnectionsCopy(Dictionary<ElementId, RoomInfo> graph)
        {
            Dictionary<ElementId, HashSet<ElementId>> copy = [];

            foreach (var kvp in graph)
            {
                ElementId roomId = kvp.Key;
                RoomInfo roomInfo = kvp.Value;

                // Создаем новый HashSet для связей этого помещения
                HashSet<ElementId> neighborIds = [];
                
                foreach (RoomInfo neighbor in roomInfo.ConnectedRooms)
                {
                    neighborIds.Add(neighbor.Room.Id);
                }

                copy[roomId] = neighborIds;
            }

            return copy;
        }

        /// <summary>
        /// Подсчитывает количество связных компонент в графе (DFS)
        /// Работает с временной структурой связей
        /// 
        /// АЛГОРИТМ:
        /// 1. Пометить все узлы как непосещенные
        /// 2. Для каждого непосещенного узла:
        ///    - Запустить DFS (обход в глубину)
        ///    - Увеличить счетчик компонент
        /// 3. Вернуть счетчик
        /// 
        /// СЛОЖНОСТЬ: O(V + E)
        /// </summary>
        private int CountConnectedComponents(Dictionary<ElementId, HashSet<ElementId>> connections, Dictionary<ElementId, RoomInfo> graph)
        {
            HashSet<ElementId> visited = [];
            int count = 0;

            foreach (ElementId roomId in connections.Keys)
            {
                if (!visited.Contains(roomId))
                {
                    DFS(roomId, connections, visited);
                    count++;
                }
            }

            return count;
        }

        /// <summary>
        /// Обход в глубину (Depth-First Search)
        /// Работает с временной структурой связей
        /// </summary>
        private void DFS(ElementId roomId, Dictionary<ElementId, HashSet<ElementId>> connections, HashSet<ElementId> visited)
        {
            visited.Add(roomId);

            if (connections.ContainsKey(roomId))
            {
                foreach (ElementId neighborId in connections[roomId])
                {
                    if (!visited.Contains(neighborId))
                    {
                        DFS(neighborId, connections, visited);
                    }
                }
            }
        }

        /// <summary>
        /// Вычисляет коэффициент кластеризации соседей
        /// 
        /// ОПРЕДЕЛЕНИЕ (спецификация п. 2, F3):
        /// Коэффициент = (количество связей между соседями) / (максимально возможных)
        /// 
        /// ФОРМУЛА:
        /// max_links = n × (n - 1) / 2, где n = количество соседей
        /// 
        /// ИНТЕРПРЕТАЦИЯ:
        /// - 0.0 → соседи не связаны между собой (признак коридора)
        /// - 1.0 → все соседи связаны (полный граф, редко встречается)
        /// - 0.5-1.0 → соседи образуют кластер (признак комнаты в квартире)
        /// 
        /// ПРИМЕР 1 (Коридор):
        /// Соседи: [Квартира1, Квартира2, Квартира3]
        /// Связи между соседями: 0 (квартиры не соединены напрямую)
        /// Коэффициент = 0 / 3 = 0.0 → ВЕС +0.25
        /// 
        /// ПРИМЕР 2 (Гостиная в квартире):
        /// Соседи: [Кухня, Спальня, Прихожая]
        /// Связи: Кухня-Прихожая, Спальня-Прихожая (2 связи)
        /// Коэффициент = 2 / 3 = 0.67 > 0.5 → ВЕС -0.25
        /// </summary>
        private double CalculateClusteringCoefficient(RoomInfo room)
        {
            List<RoomInfo> neighbors = room.ConnectedRooms;
            int n = neighbors.Count;

            if (n < 2)
            {
                return 0; // Нет смысла считать для 0-1 соседа
            }

            // Подсчитать связи между соседями
            int actualLinks = 0;
            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    if (neighbors[i].ConnectedRooms.Contains(neighbors[j]))
                    {
                        actualLinks++;
                    }
                }
            }

            // Максимально возможное количество связей
            int maxLinks = n * (n - 1) / 2;

            return (double)actualLinks / maxLinks;
        }
    }
}
