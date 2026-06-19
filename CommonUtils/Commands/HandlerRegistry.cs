namespace CommonUtils.Commands;

/// <summary>Реестр хендлеров команд. Разрешает хендлеры через делегат без DI-контейнера.</summary>
public static class HandlerRegistry
{
    private static Func<Type, object>? _resolver;
    private static int _initialized;

    /// <summary>Устанавливает функцию-резолвер. Вызывается один раз при старте.</summary>
    public static void SetResolver(Func<Type, object> resolver)
    {
        if (Interlocked.CompareExchange(ref _initialized, 1, 0) != 0)
        {
            throw new InvalidOperationException(
                $"{nameof(HandlerRegistry)}.{nameof(SetResolver)} has already been called. It must be called only once during startup.");
        }

        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
    }

    /// <summary>Возвращает хендлер типа <typeparamref name="T"/>.</summary>
    public static T Resolve<T>() where T : class
    {
        Func<Type, object>? resolver = Volatile.Read(ref _resolver);
        return resolver is null
            ? throw new InvalidOperationException(
                $"{nameof(HandlerRegistry)} is not initialized. Call {nameof(SetResolver)} during application startup.")
            : (T)resolver(typeof(T));
    }
}
