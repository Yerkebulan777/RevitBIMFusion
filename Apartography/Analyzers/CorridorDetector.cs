using Apartography.Model;
using Microsoft.Extensions.Logging;

namespace Apartography.Analyzers
{
    public class CorridorDetector(ILogger logger)
    {
        private readonly ILogger _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        /// <summary>
        /// ЭТАП 2 и 3: Детекция коридоров на основе весов
        /// </summary>
        public List<RoomInfo> DetectCorridors(CorridorWeightCalculator.GraphContext context)
        {
            try
            {
                List<RoomInfo> corridors = [];
                CorridorWeightCalculator calculator = new();

                _logger?.LogDebug("Начало детекции коридоров для {HasItems} помещений", context.Graph.Count);

                // 1. Вычисляем общую площадь этажа
                double totalArea = context.Graph.Values.Sum(r => r.RoomArea);
                double maxCorridorArea = totalArea * 0.10; // Лимит 10%

                _logger?.LogInformation("Общая площадь: {TotalArea:F2} м?. Лимит коридоров (10%): {MaxArea:F2} м?", totalArea, maxCorridorArea);

                // 2. Вычисляем веса и собираем список кандидатов
                List<(RoomInfo Room, double Weight)> candidates = [];

                foreach (RoomInfo room in context.Graph.Values)
                {
                    double weight = calculator.CalculateWeight(room, context);
                    room.CorridorWeight = weight; // Сохраняем вес
                    candidates.Add((room, weight));
                }

                // 3. Сортируем по весу (убывание)
                candidates.Sort((a, b) => b.Weight.CompareTo(a.Weight));

                // 4. Набираем коридоры
                double currentCorridorArea = 0;

                foreach ((RoomInfo? Room, double Weight) in candidates)
                {
                    // Условие выхода: вес <= 0
                    if (Weight <= 0)
                    {
                        _logger?.LogDebug("Остановка: вес {Weight:F2} <= 0 для {Name}", Weight, Room.Room.Name);
                        break;
                    }

                    // Если лимит уже исчерпан (на всякий случай)
                    if (currentCorridorArea >= maxCorridorArea)
                    {
                        _logger?.LogInformation("Лимит площади исчерпан.");
                        break;
                    }

                    // Проверка: влезает ли помещение в лимит
                    if (currentCorridorArea + Room.RoomArea <= maxCorridorArea)
                    {
                        corridors.Add(Room);
                        currentCorridorArea += Room.RoomArea;
                        _logger?.LogDebug("КОРИДОР: {Name} (Вес: {Weight:F2}, Площадь: {Area:F2}). Итого: {Sum:F2}/{Max:F2}",
                            Room.Room.Name, Weight, Room.RoomArea, currentCorridorArea, maxCorridorArea);
                    }
                    else
                    {
                        _logger?.LogDebug("ПРОПУСК: {Name} (Вес: {Weight:F2}, Площадь: {Area:F2}) - превысит лимит",
                            Room.Room.Name, Weight, Room.RoomArea);
                    }
                }

                _logger?.LogInformation("Детекция завершена: найдено {CorridorCount} коридоров. Общая площадь коридоров: {CurrentArea:F2} м?", corridors.Count, currentCorridorArea);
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
