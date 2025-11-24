using CommonUtils.Logger;
using Autodesk.Revit.DB.Architecture;

namespace ApartmentCalculator
{
    /// <summary>
    /// Обертка для RoomMappingManager, реализующая интерфейс IRoomMappingService
    /// </summary>
    internal class RoomMappingServiceWrapper(IModuleLogger? logger)
    {
        private readonly IModuleLogger? _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        private readonly RoomMappingManager _manager = new(logger);

        public void LoadMappingsFromXml()
        {
            try
            {
                _logger?.Information("Загрузка маппингов помещений");
                _manager.LoadMappingsFromXml();
            }
            catch (Exception ex)
            {
                _logger?.Error(ex, "Ошибка при загрузке маппингов помещений");
                throw;
            }
        }

        public bool TryGetMapping(Room room, out RoomMapItem? mapping)
        {
            try
            {
                _logger?.Debug("Поиск маппинга для помещения {RoomName}", room?.Name ?? "Unknown");
                bool result = _manager.TryGetMapping(room!, out mapping);
                _logger?.Debug("Маппинг найден: {Found}, Designation: {Designation}", result, mapping?.Designation ?? "null");
                return result;
            }
            catch (Exception ex)
            {
                _logger?.Error(ex, "Ошибка при поиске маппинга для помещения {RoomName}", room?.Name ?? "Unknown");
                mapping = null;
                return false;
            }
        }

        public void ClearCache()
        {
            try
            {
                _logger?.Information("Очистка кэша маппингов");
                _manager.ClearCache();
            }
            catch (Exception ex)
            {
                _logger?.Error(ex, "Ошибка при очистке кэша маппингов");
                throw;
            }
        }
    }
}