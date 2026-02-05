using AIAssistant;
using AIManager;
using Apartography;
using ExampleModule;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RevitBIMFusion.Infrastructure.DependencyInjection;
using SiteLayout;

namespace RevitBIMFusion.Infrastructure.Hosting;

public static class ServiceProviderHost
{
    private static IServiceProvider? _services;

    public static IServiceProvider Services => _services ?? throw new InvalidOperationException("Service host not started.");

    public static void Start()
    {
        if (_services is not null)
        {
            return;
        }

        var services = new ServiceCollection();

        services.AddSerilogLogging();
        services.AddTransient<ILogger>(sp => sp.GetRequiredService<ILoggerFactory>().CreateLogger("Default"));

        RegisterModules(services);

        _services = services.BuildServiceProvider();

        _services.GetService<ILoggerFactory>()?.CreateLogger("ServiceProviderHost").LogInformation("Service host started");
    }

    public static T? GetService<T>() => Services.GetService<T>();

    public static T GetRequiredService<T>() where T : notnull => Services.GetRequiredService<T>();

    public static IServiceScope CreateScope() => Services.CreateScope();

    public static void Stop()
    {
        if (_services is IDisposable disposable)
        {
            disposable.Dispose();
        }
        _services = null;
    }

    private static void RegisterModules(IServiceCollection services)
    {
        new InfrastructureModule().RegisterServices(services);
        new AIAssistantModule().RegisterServices(services);
        new AIManagerModule().RegisterServices(services);
        new ApartographyModule().RegisterServices(services);
        new SiteLayoutModule().RegisterServices(services);
        new ExampleModule.ExampleModule().RegisterServices(services);
    }
}
