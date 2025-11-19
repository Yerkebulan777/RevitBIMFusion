using ApartmentCalculator.Model;
using Autodesk.Revit.DB;

namespace ApartmentCalculator
{
    /// <summary>
    /// ОПТИМИЗАЦИЯ ПРОИЗВОДИТЕЛЬНОСТИ: Пространственный индекс для быстрого поиска соседей
    /// 
    /// ПРОБЛЕМА:
    /// При построении графа связанности нужно проверять каждую пару помещений:
    /// 
    /// <code>
    /// for (int i = 0; i < rooms.Count; i++)
    /// {
    ///     for (int j = i + 1; j < rooms.Count; j++)
    ///     {
    ///         // Проверить связь между rooms[i] и rooms[j]
    ///     }
    /// }
    /// </code>
    /// 
    /// СЛОЖНОСТЬ: O(N²)
    /// Для 100 помещений = 4950 проверок
    /// Для 200 помещений = 19900 проверок
    /// 
    /// РЕШЕНИЕ:
    /// Использовать пространственный индекс (Grid-based spatial partitioning).
    /// Разбить план на сетку ячеек и индексировать помещения по ячейкам.
    /// Проверять связь только для помещений в соседних ячейках.
    /// 
    /// НОВАЯ СЛОЖНОСТЬ: O(N × K), где K ≈ 9 (количество соседних ячеек)
    /// Для 100 помещений ≈ 900 проверок (в 5.5 раз быстрее!)
    /// 
    /// АНАЛОГИ:
    /// - Spatial hashing в игровых движках
    /// - Grid index в ГИС (Geographic Information Systems)
    /// - Quadtree (более сложная альтернатива)
    /// 
    /// ОГРАНИЧЕНИЯ:
    /// - Работает только для 2D (план этажа)
    /// - Не подходит для очень неравномерного распределения помещений
    /// - Размер ячейки критичен для производительности
    /// </summary>
    public class SpatialIndex
    {
        // ===================================================================
        // ПАРАМЕТРЫ ИНДЕКСА
        // ===================================================================

        /// <summary>
        /// Размер ячейки сетки (в миллиметрах)
        /// 
        /// ВЫБОР РАЗМЕРА:
        /// Слишком маленькая ячейка (< 5 м):
        ///   + Меньше ложных проверок
        ///   - Больше ячеек → больше памяти
        ///   - Больше вызовов GetNearbyRooms
        /// 
        /// Слишком большая ячейка (> 20 м):
        ///   + Меньше ячеек → меньше памяти
        ///   - Больше помещений в одной ячейке → приближается к O(N²)
        /// 
        /// ОПТИМАЛЬНО: 10 м (10000 мм)
        /// Типичная квартира ≈ 50-100 м² → размер ≈ 7-10 м
        /// Соседние помещения обычно в пределах 10 м
        /// </summary>
        private readonly double _cellSize;

        /// <summary>
        /// Словарь: (x, y) координата ячейки → список помещений в этой ячейке
        /// 
        /// ПРИМЕЧАНИЕ:
        /// Используем (int, int) tuple как ключ для простоты.
        /// Альтернатива: Хэш-функция для комбинации (x, y) → int
        /// </summary>
        private readonly Dictionary<(int, int), List<RoomInfo>> _grid = [];

        // ===================================================================
        // КОНСТРУКТОР
        // ===================================================================

        /// <summary>
        /// Создает пространственный индекс с заданным размером ячейки
        /// </summary>
        /// <param name="cellSizeMm">Размер ячейки в миллиметрах (по умолчанию 10 м)</param>
        public SpatialIndex(double cellSizeMm = 10000)
        {
            _cellSize = cellSizeMm;
        }

        // ===================================================================
        // ИНДЕКСАЦИЯ
        // ===================================================================

        /// <summary>
        /// Добавляет помещение в индекс
        /// 
        /// АЛГОРИТМ:
        /// 1. Получить координаты центра помещения
        /// 2. Вычислить индексы ячейки (x, y)
        /// 3. Добавить помещение в список для этой ячейки
        /// 
        /// СЛОЖНОСТЬ: O(1)
        /// 
        /// ПРИМЕЧАНИЕ:
        /// Если помещение очень большое (больше размера ячейки),
        /// оно будет находиться только в одной ячейке (где его центр).
        /// Это может привести к пропуску связей для очень больших помещений.
        /// 
        /// УЛУЧШЕНИЕ:
        /// Для больших помещений можно добавлять их в несколько ячеек,
        /// которые пересекает BoundingBox помещения.
        /// </summary>
        public void AddRoom(RoomInfo room)
        {
            try
            {
                // Получаем центр помещения
                XYZ center = GetRoomCenter(room);

                // Вычисляем индексы ячейки
                (int x, int y) = GetCellIndices(center);

                // Создаем список для ячейки, если его еще нет
                if (!_grid.ContainsKey((x, y)))
                {
                    _grid[(x, y)] = [];
                }

                // Добавляем помещение в ячейку
                _grid[(x, y)].Add(room);
            }
            catch (Exception)
            {
                // Если не удалось получить координаты, пропускаем
                // Помещение не будет проиндексировано
            }
        }

        /// <summary>
        /// Добавляет несколько помещений в индекс
        /// </summary>
        public void AddRooms(IEnumerable<RoomInfo> rooms)
        {
            foreach (RoomInfo room in rooms)
            {
                AddRoom(room);
            }
        }

        // ===================================================================
        // ПОИСК СОСЕДЕЙ
        // ===================================================================

        /// <summary>
        /// Возвращает список помещений в соседних ячейках
        /// 
        /// АЛГОРИТМ:
        /// 1. Получить координаты ячейки для заданного помещения
        /// 2. Для каждой соседней ячейки (включая текущую):
        ///    - Добавить все помещения из этой ячейки в результат
        /// 3. Вернуть список
        /// 
        /// ВИЗУАЛИЗАЦИЯ (radius = 1):
        /// 
        ///    ┌─────┬─────┬─────┐
        ///    │ -1,1│ 0,1 │ 1,1 │  ← Соседние ячейки
        ///    ├─────┼─────┼─────┤
        ///    │ -1,0│ 0,0 │ 1,0 │  ← Центральная ячейка (0,0)
        ///    ├─────┼─────┼─────┤
        ///    │-1,-1│0,-1 │1,-1 │
        ///    └─────┴─────┴─────┘
        /// 
        /// СЛОЖНОСТЬ: O(K), где K = количество помещений в соседних ячейках
        /// Обычно K << N (общее количество помещений)
        /// 
        /// ПАРАМЕТР RADIUS:
        /// - radius = 0 → только текущая ячейка (1 ячейка)
        /// - radius = 1 → текущая + 8 соседних (9 ячеек)
        /// - radius = 2 → 25 ячеек
        /// 
        /// РЕКОМЕНДАЦИЯ: radius = 1 (достаточно для большинства случаев)
        /// </summary>
        public List<RoomInfo> GetNearbyRooms(RoomInfo room, int radius = 1)
        {
            List<RoomInfo> nearby = [];

            try
            {
                // Получаем координаты центра помещения
                XYZ center = GetRoomCenter(room);

                // Вычисляем индексы ячейки
                (int cx, int cy) = GetCellIndices(center);

                // Обходим соседние ячейки
                for (int dx = -radius; dx <= radius; dx++)
                {
                    for (int dy = -radius; dy <= radius; dy++)
                    {
                        (int x, int y) = (cx + dx, cy + dy);

                        // Если ячейка существует, добавляем все помещения
                        if (_grid.TryGetValue((x, y), out List<RoomInfo>? rooms))
                        {
                            nearby.AddRange(rooms);
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Если не удалось получить координаты, возвращаем пустой список
            }

            return nearby;
        }

        /// <summary>
        /// Возвращает список помещений в указанной ячейке
        /// </summary>
        public List<RoomInfo> GetRoomsInCell(int x, int y)
        {
            if (_grid.TryGetValue((x, y), out List<RoomInfo>? rooms))
            {
                return rooms;
            }

            return [];
        }

        // ===================================================================
        // ВСПОМОГАТЕЛЬНЫЕ МЕТОДЫ
        // ===================================================================

        /// <summary>
        /// Получает координаты центра помещения
        /// 
        /// МЕТОДЫ (в порядке приоритета):
        /// 1. LocationPoint (если есть) - самый быстрый
        /// 2. Центр BoundingBox - альтернатива
        /// 3. XYZ.Zero - если ничего не доступно
        /// </summary>
        private XYZ GetRoomCenter(RoomInfo room)
        {
            // Метод 1: LocationPoint
            if (room.Room.Location is LocationPoint loc)
            {
                return loc.Point;
            }

            // Метод 2: Центр BoundingBox
            BoundingBoxXYZ? bbox = room.Room.get_BoundingBox(null);
            if (bbox != null)
            {
                return (bbox.Min + bbox.Max) / 2.0;
            }

            // Метод 3: По умолчанию
            return XYZ.Zero;
        }

        /// <summary>
        /// Вычисляет индексы ячейки для заданной точки
        /// 
        /// АЛГОРИТМ:
        /// 1. Перевести координаты из футов (Revit API) в миллиметры
        /// 2. Разделить на размер ячейки
        /// 3. Округлить вниз (floor) для получения индекса
        /// 
        /// ПРИМЕРЫ:
        /// cellSize = 10000 мм (10 м)
        /// 
        /// point = (0, 0) → cell = (0, 0)
        /// point = (5000 мм, 5000 мм) → cell = (0, 0)  // Та же ячейка
        /// point = (15000 мм, 25000 мм) → cell = (1, 2)
        /// point = (-5000 мм, 5000 мм) → cell = (-1, 0) // Отрицательные индексы допустимы
        /// 
        /// КООРДИНАТЫ:
        /// В Revit API координаты в футах. 1 фут = 304.8 мм
        /// </summary>
        private (int, int) GetCellIndices(XYZ point)
        {
            // Перевод из футов в миллиметры
            const double FEET_TO_MM = 304.8;

            double xMm = point.X * FEET_TO_MM;
            double yMm = point.Y * FEET_TO_MM;

            // Вычисление индексов ячейки
            int cellX = (int)Math.Floor(xMm / _cellSize);
            int cellY = (int)Math.Floor(yMm / _cellSize);

            return (cellX, cellY);
        }

        // ===================================================================
        // СТАТИСТИКА И ОТЛАДКА
        // ===================================================================

        /// <summary>
        /// Возвращает общее количество ячеек в индексе
        /// 
        /// ПРИМЕНЕНИЕ:
        /// Полезно для оценки эффективности индекса.
        /// Если количество ячеек близко к количеству помещений,
        /// возможно, размер ячейки слишком маленький.
        /// </summary>
        public int GetCellCount()
        {
            return _grid.Count;
        }

        /// <summary>
        /// Возвращает общее количество помещений в индексе
        /// 
        /// ПРИМЕЧАНИЕ:
        /// Некоторые помещения могут быть добавлены в несколько ячеек
        /// (если реализовано добавление по BoundingBox).
        /// В текущей реализации каждое помещение в одной ячейке.
        /// </summary>
        public int GetTotalRoomCount()
        {
            int count = 0;
            foreach (var rooms in _grid.Values)
            {
                count += rooms.Count;
            }
            return count;
        }

        /// <summary>
        /// Возвращает среднее количество помещений в ячейке
        /// 
        /// ПРИМЕНЕНИЕ:
        /// Оценка равномерности распределения помещений.
        /// 
        /// Хорошее значение: 5-15 помещений на ячейку
        /// Слишком много (> 30): размер ячейки слишком большой
        /// Слишком мало (< 3): размер ячейки слишком маленький
        /// </summary>
        public double GetAverageRoomsPerCell()
        {
            if (_grid.Count == 0)
            {
                return 0;
            }

            return (double)GetTotalRoomCount() / _grid.Count;
        }

        /// <summary>
        /// Очищает индекс (удаляет все помещения)
        /// </summary>
        public void Clear()
        {
            _grid.Clear();
        }

        /// <summary>
        /// Строковое представление для отладки
        /// </summary>
        public override string ToString()
        {
            return $"SpatialIndex(CellSize={_cellSize}mm, Cells={GetCellCount()}, " +
                   $"Rooms={GetTotalRoomCount()}, Avg={GetAverageRoomsPerCell():F1} rooms/cell)";
        }
    }

    // ===================================================================
    // ПРИМЕР ИСПОЛЬЗОВАНИЯ
    // ===================================================================

    /// <summary>
    /// Примеры использования SpatialIndex для оптимизации построения графа
    /// </summary>
    public static class SpatialIndexExample
    {
        /// <summary>
        /// ПРИМЕР 1: Построение графа с использованием индекса
        /// 
        /// БЫЛО (O(N²)):
        /// <code>
        /// for (int i = 0; i < rooms.Count; i++)
        /// {
        ///     for (int j = i + 1; j < rooms.Count; j++)
        ///     {
        ///         if (AreConnected(rooms[i], rooms[j]))
        ///         {
        ///             AddEdge(rooms[i], rooms[j]);
        ///         }
        ///     }
        /// }
        /// </code>
        /// 
        /// СТАЛО (O(N × K)):
        /// <code>
        /// SpatialIndex index = new(10000); // 10 м ячейки
        /// index.AddRooms(rooms);
        /// 
        /// foreach (var room in rooms)
        /// {
        ///     var nearby = index.GetNearbyRooms(room, radius: 1);
        ///     
        ///     foreach (var other in nearby)
        ///     {
        ///         if (room != other && AreConnected(room, other))
        ///         {
        ///             AddEdge(room, other);
        ///         }
        ///     }
        /// }
        /// </code>
        /// </summary>
        public static Dictionary<ElementId, RoomInfo> BuildGraphOptimized(
            List<RoomInfo> rooms,
            BoundaryAnalyzer analyzer)
        {
            // Создать граф
            Dictionary<ElementId, RoomInfo> graph = [];
            foreach (var room in rooms)
            {
                graph[room.Room.Id] = room;
            }

            // Создать пространственный индекс
            SpatialIndex spatialIndex = new(cellSizeMm: 10000); // 10 м
            spatialIndex.AddRooms(rooms);

            // Построить связи
            foreach (RoomInfo roomA in rooms)
            {
                // Получить только близлежащие помещения
                List<RoomInfo> nearby = spatialIndex.GetNearbyRooms(roomA, radius: 1);

                foreach (RoomInfo roomB in nearby)
                {
                    // Пропустить само помещение
                    if (roomA == roomB) continue;

                    // Проверить, есть ли дверь между помещениями
                    bool hasDoor = roomA.Doors.Any(d =>
                        d.ToRoomId == roomB.Room.Id || d.FromRoomId == roomB.Room.Id);

                    // Проверить связь через грани
                    if (analyzer.AreRoomsConnectedByBoundaries(roomA.Room, roomB.Room, hasDoor))
                    {
                        // Добавить связь (если еще не добавлена)
                        if (!roomA.ConnectedRooms.Contains(roomB))
                        {
                            roomA.ConnectedRooms.Add(roomB);
                        }
                        if (!roomB.ConnectedRooms.Contains(roomA))
                        {
                            roomB.ConnectedRooms.Add(roomA);
                        }
                    }
                }
            }

            return graph;
        }

        /// <summary>
        /// ПРИМЕР 2: Профилирование производительности
        /// 
        /// Сравнение времени выполнения O(N²) vs O(N×K)
        /// </summary>
        public static void BenchmarkPerformance(List<RoomInfo> rooms)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();

            // Метод 1: Наивный O(N²)
            sw.Restart();
            int comparisons1 = 0;
            for (int i = 0; i < rooms.Count; i++)
            {
                for (int j = i + 1; j < rooms.Count; j++)
                {
                    comparisons1++;
                    // Проверка связи...
                }
            }
            sw.Stop();
            Console.WriteLine($"Наивный метод: {comparisons1} проверок за {sw.ElapsedMilliseconds} мс");

            // Метод 2: С индексом O(N×K)
            sw.Restart();
            SpatialIndex index = new(10000);
            index.AddRooms(rooms);

            int comparisons2 = 0;
            foreach (var room in rooms)
            {
                var nearby = index.GetNearbyRooms(room, radius: 1);
                comparisons2 += nearby.Count;
            }
            sw.Stop();
            Console.WriteLine($"С индексом: {comparisons2} проверок за {sw.ElapsedMilliseconds} мс");
            Console.WriteLine($"Ускорение: {(double)comparisons1 / comparisons2:F1}x");
            Console.WriteLine($"Статистика: {index}");
        }
    }
}
