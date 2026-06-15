using ExportModule;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RevitBIMFusion.Infrastructure.DependencyInjection;
using RevitBIMFusion.Infrastructure.Worker;
using WorkerBridge;
using WorkerBridge.Core;

namespace RevitBIMFusion.Infrastructure.Hosting;

/// <summary>
/// Собирает и конфигурирует все сервисы приложения.
/// </summary>
public static class ServiceCollectionBuilder
{
    public static IServiceProvider Build()
    {
        ServiceCollection services = new();

        services.AddSerilogLogging();

        services.AddTransient<ILogger>(sp => sp.GetRequiredService<ILoggerFactory>().CreateLogger("Default"));

        InfrastructureModule.RegisterServices(services);
        ExportModuleModule.RegisterServices(services);
        WorkerBridgeModule.RegisterServices(services);
        services.AddSingleton<IBimTaskExecutor, BimTaskExecutor>();

        ServiceProvider provider = services.BuildServiceProvider();

        provider.GetRequiredService<ILoggerFactory>()
            .CreateLogger("ServiceCollectionBuilder")
            .LogInformation("Service provider built successfully");

        return provider;
    }
}
