using Microsoft.Extensions.DependencyInjection;

namespace RevitBIMFusion.Infrastructure.DependencyInjection;

/// <summary>
/// Registers shared infrastructure services for the add-in.
/// На данный момент все сервисы регистрируются в модульных RegisterServices.
/// InfrastructureModule оставлен как точка расширения для cross-module зависимостей.
/// </summary>
public static class InfrastructureModule
{
    public static void RegisterServices(IServiceCollection services)
    {
        // Зарезервировано для будущих cross-module registrations.
        // Сейчас все сервисы регистрируются в ExportModuleModule, WorkerBridgeModule и др.
    }
}
