namespace CommonUtils.Commands;

public static class HandlerRegistry
{
    private static Func<Type, object>? _resolver;

    public static void SetResolver(Func<Type, object> resolver)
    {
        if (_resolver is not null)
        {
            throw new InvalidOperationException(
                $"{nameof(HandlerRegistry)}.{nameof(SetResolver)} has already been called. It must be called only once during startup.");
        }

        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
    }

    public static T Resolve<T>() where T : class
    {
        return _resolver is null
            ? throw new InvalidOperationException(
                $"{nameof(HandlerRegistry)} is not initialized. Call {nameof(SetResolver)} during application startup.")
            : (T)_resolver(typeof(T));
    }
}
