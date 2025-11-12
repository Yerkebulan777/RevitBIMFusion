using ApartmentCalculator.Model;
using Autodesk.Revit.DB.Architecture;

namespace ApartmentCalculator.Interfaces
{
    /// <summary>
    /// Интерфейс для сервиса маппинга помещений
    /// </summary>
    public interface IRoomMappingService
    {
        /// <summary>
        /// Загружает маппинги помещений из XML файла
        /// </summary>
        void LoadMappingsFromXml();

        /// <summary>
        /// Т пытается получить маппинг для помещения
        /// </summary>
        /// <param name="room">Помещение для маппинга</param>
        /// <param name="mapping">Найденный маппинг (если успешно)</param>
        /// <returns>True если маппинг найден, иначе false</returns>
        bool TryGetMapping(Room room, out RoomMapItem? mapping);

        /// <summary>
        /// Очищает кэш маппингов
        /// </summary>
        void ClearCache();
    }
}