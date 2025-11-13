using ApartmentCalculator.Interfaces;
using CommonUtils.Logger;

namespace ApartmentCalculator
{
    /// <summary>
    /// Обертка для статического RoomMappingManager, реализующая интерфейс IRoomMappingService
    /// </summary>
    internal class RoomMappingServiceWrapper(IModuleLogger? logger) : IRoomMappingService
    {
        private readonly IModuleLogger? _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        public void LoadMappingsFromXml()
        {
            try
            {
                _logger?.Information("Загрузка маппингов помещений");
                RoomMappingManager.LoadMappingsFromXml();
            }
            catch (Exception ex)
            {
                _logger?.Error(ex, "Ошибка при загрузке маппингов помещений");
                throw;
            }
        }

        public bool TryGetMapping(Autodesk.Revit.DB.Architecture.Room room, out RoomMapItem? mapping)
        {
            try
            {
                _logger?.Debug("Поиск маппинга для помещения {RoomName}", room?.Name ?? "Unknown");
                bool result = RoomMappingManager.TryGetMapping(room, out mapping);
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
                RoomMappingManager.ClearCache();
            }
            catch (Exception ex)
            {
                _logger?.Error(ex, "Ошибка при очистке кэша маппингов");
                throw;
            }
        }
    }
}