using Microsoft.Extensions.DependencyInjection;
using ApartmentCalculator.Interfaces;
using CommonUtils.Logger;

namespace ApartmentCalculator
{
    /// <summary>
    /// Расширения для регистрации сервисов в DI контейнере
    /// </summary>
    public static class ServiceCollectionExtensions
    {
        /// <summary>
        /// Регистрирует сервисы ApartmentCalculator
        /// </summary>
        /// <param name="services">Коллекция сервисов</param>
        /// <returns>Коллекция сервисов для цепочки вызовов</returns>
        public static IServiceCollection AddApartmentCalculatorServices(this IServiceCollection services)
        {
            // Регистрируем интерфейсы и реализации
            services.AddScoped<IBuildingAnalyzer, BuildingAnalyzer>();
            
            // RoomMappingService будет реализован как обёртка над статическим RoomMappingManager
            services.AddScoped<IRoomMappingService>(provider => 
                new RoomMappingServiceWrapper(provider.GetService<IModuleLogger>()));
            
            // Регистрируем конфигурации
            services.AddSingleton<CorridorDetectionConfig>(CorridorDetectionConfig.GetValidatedConfig);
            
            // Логгеры
            services.AddScoped<IModuleLogger>(provider => 
                LoggerFactory.CreateLogger<BuildingAnalyzer>());
            
            return services;
        }
    }

    /// <summary>
    /// Обертка для статического RoomMappingManager, реализующая интерфейс IRoomMappingService
    /// </summary>
    internal class RoomMappingServiceWrapper : IRoomMappingService
    {
        private readonly IModuleLogger? _logger;

        public RoomMappingServiceWrapper(IModuleLogger? logger)
        {
            _logger = logger;
        }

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

        public bool TryGetMapping(Autodesk.Revit.DB.Architecture.Room room, out ApartmentCalculator.Model.RoomMapItem? mapping)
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