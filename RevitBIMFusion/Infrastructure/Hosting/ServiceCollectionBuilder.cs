using AIAssistant;
using AIManager;
using Apartography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ResaveGuard;
using RevitBIMFusion.Infrastructure.DependencyInjection;
using SiteLayout;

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
        ApartographyModule.RegisterServices(services);
        AIAssistantModule.RegisterServices(services);
        ResaveGuardModule.RegisterServices(services);
        SiteLayoutModule.RegisterServices(services);
        AIManagerModule.RegisterServices(services);

        ServiceProvider provider = services.BuildServiceProvider();

        provider.GetRequiredService<ILoggerFactory>()
            .CreateLogger("ServiceCollectionBuilder")
            .LogInformation("Service provider built successfully");

        return provider;
    }
}
