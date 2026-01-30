namespace CommonUtils.Commands;

public static class ServiceProviderAccessor
{
    public static IServiceProvider? Services
    {
        get =>
        field ?? throw new InvalidOperationException("ServiceProviderAccessor not initialized"); private set;
    }

    public static void Initialize(IServiceProvider services)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(services, nameof(services));
        Services = services;
    }

    public static void Reset()
    {
        Services = null;
    }
}
