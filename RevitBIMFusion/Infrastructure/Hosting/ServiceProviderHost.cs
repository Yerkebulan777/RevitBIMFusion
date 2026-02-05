using AIAssistant;
using AIManager;
using Apartography;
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

        ServiceCollection services = new();

        _ = services.AddSerilogLogging();

        _ = services.AddTransient<ILogger>(sp => sp.GetRequiredService<ILoggerFactory>().CreateLogger("Default"));

        RegisterModules(services);

        _services = services.BuildServiceProvider();

        _services.GetService<ILoggerFactory>()?.CreateLogger("ServiceProviderHost").LogInformation("Service host started");
    }

    public static T? GetService<T>()
    {
        return Services.GetService<T>();
    }

    public static T GetRequiredService<T>() where T : notnull
    {
        return Services.GetRequiredService<T>();
    }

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
        InfrastructureModule.RegisterServices(services);
        ApartographyModule.RegisterServices(services);
        AIAssistantModule.RegisterServices(services);
        AIManagerModule.RegisterServices(services);
        SiteLayoutModule.RegisterServices(services);
    }



}
