using Microsoft.Extensions.DependencyInjection;

namespace CommonUtils.Hosting;

public static class ServiceProviderHost
{
    public static IServiceProvider? Services { get; private set; }

    public static void Initialize(IServiceProvider serviceProvider)
    {
        if (serviceProvider is null)
        {
            throw new ArgumentNullException(nameof(serviceProvider));
        }

        Services = serviceProvider;
    }

    public static T GetRequiredService<T>() where T : class
    {
        if (Services is null)
        {
            throw new InvalidOperationException("Service provider is not initialized.");
        }

        return Services.GetRequiredService<T>();
    }

    public static void Stop()
    {
        if (Services is IDisposable disposable)
        {
            disposable.Dispose();
        }

        Services = null;
    }
}
