using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace ApartmentCalculator
{
    /// <summary>
    /// ЭТАП 1 СПЕЦИФИКАЦИИ: Анализ границ помещений для построения графа связанности
    /// 
    /// НАЗНАЧЕНИЕ:
    /// Определяет связь между помещениями на основе анализа их граней (BoundarySegments),
    /// а не только через двери. Это критично для корректной группировки квартир.
    /// 
    /// ПРОБЛЕМА, КОТОРУЮ РЕШАЕТ:
    /// Текущая реализация связывает помещения ТОЛЬКО через двери.
    /// Если в квартире есть комнаты без дверей (открытая планировка), они не группируются.
    /// 
    /// АЛГОРИТМ (из спецификации п. 1.1-1.3):
    /// Для каждой пары помещений (A, B):
    ///   1. Получить BoundarySegments (отрезки границ)
    ///   2. Проверить УСЛОВИЕ 1: Параллельность граней (угол < 5°)
    ///   3. Проверить УСЛОВИЕ 2: Близость (< 0.5 м) И есть дверь между A и B
    ///   4. Проверить УСЛОВИЕ 3: Проекционное перекрытие ≥ 1000 мм
    ///   5. Если (УСЛОВИЕ 1) И (УСЛОВИЕ 2 ИЛИ УСЛОВИЕ 3) → связать помещения
    /// 
    /// ПРИМЕР ИСПОЛЬЗОВАНИЯ:
    /// <code>
    /// var analyzer = new BoundaryAnalyzer();
    /// var segmentsA = analyzer.GetBoundarySegments(roomA);
    /// var segmentsB = analyzer.GetBoundarySegments(roomB);
    /// 
    /// foreach (var lineA in segmentsA)
    /// {
    ///     foreach (var lineB in segmentsB)
    ///     {
    ///         if (analyzer.AreParallel(lineA, lineB))
    ///         {
    ///             double dist = analyzer.DistanceBetweenParallelLines(lineA, lineB);
    ///             double overlap = analyzer.GetOverlapLength(lineA, lineB);
    ///             
    ///             if ((dist < 500 && hasDoor) || overlap >= 1000)
    ///             {
    ///                 // Связать помещения
    ///             }
    ///         }
    ///     }
    /// }
    /// </code>
    /// </summary>
    public class BoundaryAnalyzer
    {
        // Константы из спецификации
        private const double MIN_SEGMENT_LENGTH_MM = 500;   // Минимальная длина отрезка (п. 1.1)
        private const double PARALLEL_TOLERANCE_DEG = 5.0;  // Допуск параллельности (п. 1.2)
        private const double MAX_DISTANCE_MM = 500;         // Максимальное расстояние между гранями (п. 1.2)
        private const double MIN_OVERLAP_MM = 1000;         // Минимальное проекционное перекрытие (п. 1.2)
        private const double FEET_TO_MM = 304.8;            // Коэффициент перевода футов в мм

        /// <summary>
        /// Извлекает отрезки границ помещения
        /// 
        /// АЛГОРИТМ (спецификация п. 1.1):
        /// 1. Получить BoundarySegments для помещения
        /// 2. Отфильтровать короткие отрезки (< 500 мм)
        /// 3. Отфильтровать непрямые отрезки (оставить только Line)
        /// 
        /// ПРИМЕЧАНИЯ:
        /// - BoundarySegments возвращают список контуров (внешний + внутренние дыры)
        /// - Каждый контур = список сегментов (Curve)
        /// - Curve может быть Line, Arc, NurbSpline и т.д.
        /// - Мы берем только прямые (Line), т.к. для них проще проверять параллельность
        /// </summary>
        /// <param name="room">Помещение для анализа</param>
        /// <returns>Список прямых отрезков границ длиной > 500 мм</returns>
        public List<Line> GetBoundarySegments(Room room)
        {
            List<Line> segments = [];

            try
            {
                // Получаем границы помещения
                // SpatialElementBoundaryOptions - опции для извлечения границ
                IList<IList<BoundarySegment>> boundaries = 
                    room.GetBoundarySegments(new SpatialElementBoundaryOptions());

                // Обход всех контуров (обычно 1 внешний + 0-N внутренних)
                foreach (var loop in boundaries)
                {
                    foreach (var segment in loop)
                    {
                        // Проверяем, что сегмент - прямая линия
                        if (segment.GetCurve() is Line line)
                        {
                            // Длина в футах (Revit API) → переводим в мм
                            double lengthMm = line.Length * FEET_TO_MM;

                            // ФИЛЬТР: Пропускаем короткие отрезки (спецификация п. 1.1)
                            // Короткие отрезки = шум (небольшие выступы, углы)
                            if (lengthMm > MIN_SEGMENT_LENGTH_MM)
                            {
                                segments.Add(line);
                            }
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Если не удалось получить границы, возвращаем пустой список
                // Это нормально для помещений с недопустимой геометрией
            }

            return segments;
        }

        /// <summary>
        /// Проверяет параллельность двух линий
        /// 
        /// МАТЕМАТИКА:
        /// 1. Нормализуем векторы направлений обеих линий
        /// 2. Вычисляем скалярное произведение (dot product)
        /// 3. Если линии параллельны, dot = ±1 (направления совпадают или противоположны)
        /// 4. Угол между векторами = arccos(|dot|)
        /// 5. Проверяем, что угол < 5° (спецификация п. 1.2 УСЛОВИЕ 1)
        /// 
        /// ПОЧЕМУ ВАЖНО:
        /// Параллельные грани = признак общей стены между помещениями.
        /// Без этой проверки будем пытаться связать помещения через случайные стены.
        /// </summary>
        /// <param name="line1">Первая линия</param>
        /// <param name="line2">Вторая линия</param>
        /// <param name="toleranceDeg">Допустимое отклонение от параллельности (градусы)</param>
        /// <returns>true, если угол между линиями < toleranceDeg</returns>
        public bool AreParallel(Line line1, Line line2, double toleranceDeg = PARALLEL_TOLERANCE_DEG)
        {
            // Получаем направления линий
            XYZ dir1 = (line1.GetEndPoint(1) - line1.GetEndPoint(0)).Normalize();
            XYZ dir2 = (line2.GetEndPoint(1) - line2.GetEndPoint(0)).Normalize();

            // Скалярное произведение (dot product)
            // Если линии параллельны: dot = ±1
            // Если перпендикулярны: dot = 0
            double dotProduct = Math.Abs(dir1.DotProduct(dir2));

            // Угол между векторами (в радианах)
            // arccos принимает значения от -1 до 1, поэтому используем Clamp
            double angleRadians = Math.Acos(Math.Max(-1.0, Math.Min(1.0, dotProduct)));

            // Переводим в градусы
            double angleDegrees = angleRadians * 180.0 / Math.PI;

            // Проверяем допуск (спецификация: < 5°)
            return angleDegrees < toleranceDeg;
        }

        /// <summary>
        /// Вычисляет расстояние между двумя параллельными линиями
        /// 
        /// МАТЕМАТИКА:
        /// 1. Берем любую точку на line1 (например, start)
        /// 2. Вычисляем нормаль к line2 (перпендикулярный вектор)
        /// 3. Проецируем вектор от точки к line2 на нормаль
        /// 4. Длина проекции = расстояние между линиями
        /// 
        /// ПРИМЕНЕНИЕ (спецификация п. 1.2 УСЛОВИЕ 2):
        /// Если расстояние < 0.5 м (500 мм) И между помещениями есть дверь →
        /// это признак общей стены с дверным проемом → связать помещения
        /// 
        /// ПРИМЕЧАНИЕ:
        /// Метод корректен только для параллельных линий!
        /// Сначала проверьте AreParallel(), затем вызывайте этот метод.
        /// </summary>
        /// <param name="line1">Первая линия</param>
        /// <param name="line2">Вторая линия (параллельная первой)</param>
        /// <returns>Расстояние в миллиметрах</returns>
        public double DistanceBetweenParallelLines(Line line1, Line line2)
        {
            // Берем произвольную точку на line1
            XYZ point = line1.GetEndPoint(0);

            // Направление line2
            XYZ direction = line2.Direction;

            // Нормаль к line2 (перпендикулярный вектор в плоскости XY)
            // CrossProduct с осью Z дает вектор, перпендикулярный direction
            XYZ normal = direction.CrossProduct(XYZ.BasisZ).Normalize();

            // Вектор от точки на line1 к точке на line2
            XYZ toLine2 = line2.GetEndPoint(0) - point;

            // Проекция на нормаль = расстояние между линиями
            double distanceFeet = Math.Abs(toLine2.DotProduct(normal));

            // Переводим в миллиметры
            return distanceFeet * FEET_TO_MM;
        }

        /// <summary>
        /// Вычисляет длину проекционного перекрытия двух линий
        /// 
        /// ГЕОМЕТРИЧЕСКИЙ СМЫСЛ:
        /// Проецируем line1 на line2 и смотрим, насколько их проекции перекрываются.
        /// 
        /// ПРИМЕР:
        /// line1:  |-----------|
        /// line2:       |-------------|
        /// overlap:     |------|
        /// 
        /// ПРИМЕНЕНИЕ (спецификация п. 1.2 УСЛОВИЕ 3):
        /// Если перекрытие ≥ 1000 мм → помещения имеют длинную общую стену →
        /// связать их, даже если между ними нет двери
        /// 
        /// АЛГОРИТМ:
        /// 1. Проецируем концы line1 на line2
        /// 2. Вычисляем параметры т1, т2 на line2 (от 0 до 1)
        /// 3. Находим пересечение отрезков [0, 1] и [t1, t2]
        /// 4. Длина пересечения × длина line2 = длина перекрытия
        /// 
        /// ПРИМЕЧАНИЕ:
        /// Метод работает для любых линий (не обязательно параллельных),
        /// но для непараллельных линий результат может быть бессмысленным.
        /// </summary>
        /// <param name="line1">Первая линия</param>
        /// <param name="line2">Вторая линия</param>
        /// <returns>Длина перекрытия в миллиметрах</returns>
        public double GetOverlapLength(Line line1, Line line2)
        {
            // Проецируем концы line1 на line2
            XYZ p1Start = ProjectPointOnLine(line1.GetEndPoint(0), line2);
            XYZ p1End = ProjectPointOnLine(line1.GetEndPoint(1), line2);

            // Концы line2
            XYZ p2Start = line2.GetEndPoint(0);
            XYZ p2End = line2.GetEndPoint(1);

            // Вычисляем параметры проекций на line2 (от 0 до 1)
            // t=0 соответствует p2Start, t=1 соответствует p2End
            double t1 = GetParameterOnLine(p1Start, line2);
            double t2 = GetParameterOnLine(p1End, line2);

            // Нормализуем порядок (t1 < t2)
            if (t1 > t2)
            {
                (t1, t2) = (t2, t1);
            }

            // Находим пересечение отрезков [0, 1] и [t1, t2]
            double overlapStart = Math.Max(0, t1);
            double overlapEnd = Math.Min(1, t2);

            // Если есть перекрытие (overlapEnd > overlapStart)
            if (overlapEnd > overlapStart)
            {
                // Длина перекрытия = (overlapEnd - overlapStart) × длина line2
                double overlapLengthFeet = (overlapEnd - overlapStart) * line2.Length;
                return overlapLengthFeet * FEET_TO_MM;
            }

            // Нет перекрытия
            return 0;
        }

        /// <summary>
        /// Проецирует точку на линию (ортогональная проекция)
        /// 
        /// МАТЕМАТИКА:
        /// 1. Вектор от начала линии к точке: v = point - lineStart
        /// 2. Направление линии: d = (lineEnd - lineStart).Normalize()
        /// 3. Проекция v на d: t = v · d
        /// 4. Точка проекции: lineStart + t × d
        /// </summary>
        private XYZ ProjectPointOnLine(XYZ point, Line line)
        {
            XYZ lineStart = line.GetEndPoint(0);
            XYZ lineEnd = line.GetEndPoint(1);
            XYZ direction = (lineEnd - lineStart).Normalize();

            XYZ toPoint = point - lineStart;
            double t = toPoint.DotProduct(direction);

            return lineStart + t * direction;
        }

        /// <summary>
        /// Вычисляет параметр точки на линии (от 0 до 1)
        /// 
        /// t = 0 → точка в начале линии
        /// t = 1 → точка в конце линии
        /// t < 0 или t > 1 → точка за пределами отрезка
        /// </summary>
        private double GetParameterOnLine(XYZ point, Line line)
        {
            XYZ lineStart = line.GetEndPoint(0);
            XYZ lineEnd = line.GetEndPoint(1);
            
            XYZ toPoint = point - lineStart;
            XYZ lineVector = lineEnd - lineStart;
            
            double lineLength = lineVector.GetLength();
            
            if (lineLength < 1e-6)
            {
                return 0; // Линия вырождена в точку
            }
            
            return toPoint.DotProduct(lineVector) / (lineLength * lineLength);
        }

        /// <summary>
        /// Проверяет связь между двумя помещениями на основе их граней
        /// 
        /// ОСНОВНОЙ АЛГОРИТМ (спецификация п. 1.2-1.3):
        /// Для каждой пары отрезков (A, B):
        ///   IF (ПАРАЛЛЕЛЬНЫ) AND (
        ///       (РАССТОЯНИЕ < 500 мм AND ЕСТЬ ДВЕРЬ) OR
        ///       (ПЕРЕКРЫТИЕ ≥ 1000 мм)
        ///   )
        ///   THEN связать помещения
        /// 
        /// ПРИМЕНЕНИЕ:
        /// Используется в RoomGraphBuilder для дополнения связей, построенных через двери.
        /// </summary>
        /// <param name="roomA">Первое помещение</param>
        /// <param name="roomB">Второе помещение</param>
        /// <param name="hasDoorConnection">Есть ли дверь между помещениями</param>
        /// <returns>true, если помещения связаны (имеют общую стену)</returns>
        public bool AreRoomsConnectedByBoundaries(Room roomA, Room roomB, bool hasDoorConnection)
        {
            List<Line> segmentsA = GetBoundarySegments(roomA);
            List<Line> segmentsB = GetBoundarySegments(roomB);

            // Проверяем каждую пару отрезков
            foreach (Line lineA in segmentsA)
            {
                foreach (Line lineB in segmentsB)
                {
                    // УСЛОВИЕ 1: Параллельность (спецификация п. 1.2)
                    if (!AreParallel(lineA, lineB))
                    {
                        continue; // Не параллельны → пропускаем
                    }

                    // УСЛОВИЕ 2: Близость И наличие двери (спецификация п. 1.2)
                    double distance = DistanceBetweenParallelLines(lineA, lineB);
                    bool condition2 = (distance < MAX_DISTANCE_MM && hasDoorConnection);

                    // УСЛОВИЕ 3: Проекционное перекрытие (спецификация п. 1.2)
                    double overlap = GetOverlapLength(lineA, lineB);
                    bool condition3 = (overlap >= MIN_OVERLAP_MM);

                    // Проверка: (УСЛОВИЕ 1) И (УСЛОВИЕ 2 ИЛИ УСЛОВИЕ 3)
                    if (condition2 || condition3)
                    {
                        return true; // Помещения связаны
                    }
                }
            }

            return false; // Нет связи
        }
    }
}
