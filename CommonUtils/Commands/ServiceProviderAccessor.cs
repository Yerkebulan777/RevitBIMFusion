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
        Services = services ?? throw new ArgumentNullException(nameof(services));
    }

    public static void Reset()
    {
        Services = null;
    }
}
