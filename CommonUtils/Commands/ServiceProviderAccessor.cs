namespace CommonUtils.Commands;

public static class ServiceProviderAccessor
{
    private static IServiceProvider? _services;

    public static IServiceProvider Services =>
        _services ?? throw new InvalidOperationException("ServiceProviderAccessor not initialized");

    public static void Initialize(IServiceProvider services) =>
        _services = services ?? throw new ArgumentNullException(nameof(services));

    public static void Reset() => _services = null;
}
