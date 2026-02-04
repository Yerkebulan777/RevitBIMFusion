using CommonUtils.Guards;

namespace CommonUtils.Commands;

public static class ServiceProviderAccessor
{
    private static Lazy<IServiceProvider>? _services;

    public static IServiceProvider? Services
    {
        get => _services?.Value ?? throw new InvalidOperationException("ServiceProviderAccessor not initialized");
    }

    public static void Configure(Func<IServiceProvider> serviceFactory)
    {
        ArgumentGuard.ThrowIfNull(serviceFactory, nameof(serviceFactory));
        _services = new Lazy<IServiceProvider>(serviceFactory, true);
    }

    public static void Initialize(IServiceProvider services)
    {
        ArgumentGuard.ThrowIfNull(services, nameof(services));
        _services = new Lazy<IServiceProvider>(() => services, true);
    }

    public static void Reset()
    {
        _services = null;
    }
}
