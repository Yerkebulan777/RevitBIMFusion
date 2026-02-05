using AIAssistant;
using AIManager;
using Apartography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ResaveGuard;
using RevitBIMFusion.Infrastructure.DependencyInjection;
using SiteLayout;

namespace RevitBIMFusion.Infrastructure.Hosting;

public static class ServiceProviderHost
{
    private static IServiceProvider? _services;

    public static IServiceProvider Services => _services ?? throw new InvalidOperationException("Service host not started.");

    public static void Start()
    {
        if (_services is null)
        {
            ServiceCollection services = new();

            _ = services.AddSerilogLogging();

            _ = services.AddTransient<ILogger>(sp => sp.GetRequiredService<ILoggerFactory>().CreateLogger("Default"));

            InfrastructureModule.RegisterServices(services);
            ApartographyModule.RegisterServices(services);
            AIAssistantModule.RegisterServices(services);
            ResaveGuardModule.RegisterServices(services);
            SiteLayoutModule.RegisterServices(services);
            AIManagerModule.RegisterServices(services);

            _services = services.BuildServiceProvider();

            _services.GetService<ILoggerFactory>()?.CreateLogger("ServiceProviderHost").LogInformation("Service host started");
        }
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



}
