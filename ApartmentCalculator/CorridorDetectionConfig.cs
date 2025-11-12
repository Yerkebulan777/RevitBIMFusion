using CommonUtils.Logger;

namespace ApartmentCalculator
{
    /// <summary>
    /// Конфигурация для детекции коридоров
    /// </summary>
    public class CorridorDetectionConfig
    {
        private static readonly IModuleLogger _logger = LoggerFactory.CreateLogger<CorridorDetectionConfig>();

        /// <summary>
        /// Минимальная площадь коридора (кв.м)
        /// </summary>
        public int CorridorArea { get; set; } = 15;

        /// <summary>
        /// Минимальное количество дверей для коридора
        /// </summary>
        public int CorridorDoorCount { get; set; } = 5;

        /// <summary>
        /// Минимальная ширина двери для коридора (мм)
        /// </summary>
        public int CorridorDoorWidth { get; set; } = 1200;

        /// <summary>
        /// Проверяет валидность конфигурации
        /// </summary>
        public bool IsValid(out string? errorMessage)
        {
            errorMessage = null;

            if (CorridorArea <= 0)
            {
                errorMessage = "Площадь коридора должна быть положительным числом";
                return false;
            }

            if (CorridorDoorCount <= 0)
            {
                errorMessage = "Количество дверей должно быть положительным числом";
                return false;
            }

            if (CorridorDoorWidth <= 0)
            {
                errorMessage = "Ширина двери должна быть положительным числом";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Валидация с логированием
        /// </summary>
        public void ValidateAndLog()
        {
            if (!IsValid(out string? errorMessage))
            {
                _logger?.Warning("Некорректная конфигурация детекции коридоров: {Error}", errorMessage);
                
                // Устанавливаем значения по умолчанию
                CorridorArea = 15;
                CorridorDoorCount = 5;
                CorridorDoorWidth = 1200;
                
                _logger?.Information("Установлены значения по умолчанию: Area={Area}, DoorCount={Count}, DoorWidth={Width}",
                    CorridorArea, CorridorDoorCount, CorridorDoorWidth);
            }
            else
            {
                _logger?.Debug("Конфигурация детекции коридоров валидна: Area={Area}, DoorCount={Count}, DoorWidth={Width}",
                    CorridorArea, CorridorDoorCount, CorridorDoorWidth);
            }
        }

        /// <summary>
        /// Получает копию конфигурации с валидацией
        /// </summary>
        public static CorridorDetectionConfig GetValidatedConfig()
        {
            var config = new CorridorDetectionConfig();
            config.ValidateAndLog();
            return config;
        }

        public override string ToString()
        {
            return $"CorridorDetectionConfig(Area={CorridorArea}, DoorCount={CorridorDoorCount}, DoorWidth={CorridorDoorWidth})";
        }
    }
}