namespace CommonUtils.Commands;

public static class ServiceProviderAccessor
{
    public static IServiceProvider? Services { get; private set; }

    public static void Set(IServiceProvider services) => Services = services;

    public static void Reset() => Services = null;
}
