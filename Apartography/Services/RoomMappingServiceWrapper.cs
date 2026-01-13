using Apartography.Model;
using Autodesk.Revit.DB.Architecture;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Apartography.Services
{
    /// <summary>
    /// Обертка для RoomMappingManager, реализующая интерфейс IRoomMappingService
    /// </summary>
    internal class RoomMappingServiceWrapper
    {
        private readonly ILogger _logger;
        private readonly RoomMappingManager _manager;

        public RoomMappingServiceWrapper(ILogger? logger)
        {
            _logger = logger ?? NullLogger.Instance;
            _manager = new RoomMappingManager(_logger);
        }

        public void LoadMappingsFromXml()
        {
            try
            {
                _logger.LogInformation("Загрузка маппингов помещений");
                _manager.LoadMappingsFromXml();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Ошибка при загрузке маппингов помещений");
                throw;
            }
        }

        public bool TryGetMapping(Room room, out RoomMapItem? mapping)
        {
            try
            {
                _logger.LogDebug("Поиск маппинга для помещения {RoomName}", room?.Name ?? "Unknown");
                bool result = _manager.TryGetMapping(room!, out mapping);
                _logger.LogDebug("Маппинг найден: {Found}, Designation: {Designation}", result, mapping?.Designation ?? "null");
                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Ошибка при поиске маппинга для помещения {RoomName}", room?.Name ?? "Unknown");
                mapping = null;
                return false;
            }
        }

        public void ClearCache()
        {
            try
            {
                _logger.LogInformation("Очистка кэша маппингов");
                _manager.ClearCache();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Ошибка при очистке кэша маппингов");
                throw;
            }
        }
    }
}
