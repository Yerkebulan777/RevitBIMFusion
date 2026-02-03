using CommonUtils.Guards;

namespace CommonUtils.Commands;

public static class ServiceProviderAccessor
{
    private static IServiceProvider? _services;

    public static IServiceProvider? Services
    {
        get => _services ?? throw new InvalidOperationException("ServiceProviderAccessor not initialized");
        private set => _services = value;
    }

    public static void Initialize(IServiceProvider services)
    {
        ArgumentGuard.ThrowIfNull(services, nameof(services));
        Services = services;
    }

    public static void Reset()
    {
        Services = null;
    }
}
