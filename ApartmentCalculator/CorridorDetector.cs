using ApartmentCalculator.Model;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace ApartmentCalculator
{
    public class CorridorDetector
    {
        private readonly ILogger _logger;

        public CorridorDetector(ILogger logger)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        /// <summary>
        /// ЭТАП 2 и 3: Детекция коридоров на основе весов
        /// </summary>
        public List<RoomInfo> DetectCorridors(CorridorWeightCalculator.GraphContext context)
        {
            try
            {
                List<RoomInfo> corridors = [];
                CorridorWeightCalculator calculator = new();

                _logger?.LogDebug("Начало расчета весов коридорности для {Count} помещений", context.Graph.Count);

                // 1. Вычисляем веса для всех помещений
                Dictionary<RoomInfo, double> weights = [];
                foreach (RoomInfo room in context.Graph.Values)
                {
                    double weight = calculator.CalculateWeight(room, context);
                    room.CorridorWeight = weight; // Сохраняем вес в RoomInfo (если добавим туда поле) или просто используем локально
                    weights[room] = weight;
                    
                    // Логируем для отладки
                    // _logger?.LogDebug("Помещение {Name}: Вес = {Weight:F2}", room.Room.Name, weight);
                }

                // 2. Адаптивный порог (ЭТАП 3.1)
                
                // Шаг 1: Выбрать "с наиболее высоким весом" (порог > 1)
                var obviousCorridors = weights.Where(p => p.Value > 1.0).ToList();
                
                // Шаг 2: Отфильтровать помещения с весом <= 0 (точно не коридоры)
                var potentialCorridors = weights.Where(p => p.Value > 0).ToList();

                // Шаг 3: Вычислить порог
                double threshold = 0.5; // Дефолтный порог
                
                if (obviousCorridors.Count > 0)
                {
                    // Средний вес явных коридоров
                    double avgObviousWeight = obviousCorridors.Average(p => p.Value);
                    // Можно использовать долю от среднего, но спецификация говорит просто "вычислить порог"
                    // Используем консервативный подход: если есть явные, берем их и те, что близки к ним
                    threshold = Math.Min(0.5, avgObviousWeight * 0.5); 
                }

                _logger?.LogInformation("Порог коридорности: {Threshold:F2}. Явных коридоров (>1.0): {Count}", threshold, obviousCorridors.Count);

                // 3. Классификация (ЭТАП 3.2)
                foreach (var pair in weights)
                {
                    RoomInfo room = pair.Key;
                    double weight = pair.Value;

                    if (weight > threshold)
                    {
                        corridors.Add(room);
                        _logger?.LogDebug("КОРИДОР: {Name} (Вес: {Weight:F2})", room.Room.Name, weight);
                    }
                    else
                    {
                         // _logger?.LogDebug("НЕ КОРИДОР: {Name} (Вес: {Weight:F2})", room.Room.Name, weight);
                    }
                }

                _logger?.LogInformation("Детекция завершена: найдено {CorridorCount} коридоров", corridors.Count);
                return corridors;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Ошибка при детекции коридоров");
                throw new InvalidOperationException("Ошибка при детекции коридоров", ex);
            }
        }
    }
}
