using Microsoft.Extensions.DependencyInjection;

namespace CommonUtils.Hosting;

/// <summary>
/// Централизованный хост для доступа к IServiceProvider.
/// Инициализируется один раз при старте приложения.
/// </summary>
public static class ServiceProviderHost
{
    private static IServiceProvider? _services;

    public static IServiceProvider Services =>
        _services ?? throw new InvalidOperationException("Service host not initialized.");

    public static void Initialize(IServiceProvider services)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
    }

    public static T? GetService<T>() => Services.GetService<T>();

    public static T GetRequiredService<T>() where T : notnull => Services.GetRequiredService<T>();

    public static void Stop()
    {
        if (_services is IDisposable disposable)
        {
            disposable.Dispose();
        }
        _services = null;
    }
}
