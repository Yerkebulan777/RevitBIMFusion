using Microsoft.Extensions.DependencyInjection;

namespace RevitBIMFusion.Infrastructure.DependencyInjection;

/// <summary>
/// Registers shared infrastructure services for the add-in.
/// На данный момент все сервисы регистрируются в модульных RegisterServices.
/// InfraModule оставлен как точка расширения для cross-module зависимостей.
/// </summary>
public static class InfraModule
{
    public static void RegisterServices(IServiceCollection services)
    {
        // Зарезервировано для будущих cross-module registrations.
        // Сейчас все сервисы регистрируются в ExportModuleModule, WorkerBridgeModule и др.
    }
}
