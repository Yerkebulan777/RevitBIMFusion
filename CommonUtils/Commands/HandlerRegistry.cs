namespace CommonUtils.Commands;

/// <summary>
/// Static handler registry that resolves command handlers via a configurable
/// delegate. Used by <c>RevitCommand&lt;T&gt;</c> to create handlers without a
/// DI container.
/// </summary>
/// <remarks>
/// <para>
/// At startup, <c>AppServices.Initialize()</c> calls <see cref="SetResolver"/>
/// to register the resolver function. During command execution,
/// <c>ExternalCommandExtensions.ResolveHandler&lt;T&gt;()</c> calls
/// <see cref="Resolve&lt;T&gt;"/> to get the handler instance.
/// </para>
/// <para>
/// This indirection avoids a circular project reference: both RevitUtils and
/// RevitBIMFusion reference CommonUtils, so the registry lives here, while the
/// actual handler creation logic lives in RevitBIMFusion (where all services
/// are known).
/// </para>
/// </remarks>
public static class HandlerRegistry
{
    private static Func<Type, object>? _resolver;
    private static int _initialized;

    /// <summary>
    /// Sets the resolver function. Must be called once at startup before any
    /// command is executed. Throws if called more than once.
    /// </summary>
    public static void SetResolver(Func<Type, object> resolver)
    {
        if (Interlocked.CompareExchange(ref _initialized, 1, 0) != 0)
        {
            throw new InvalidOperationException(
                $"{nameof(HandlerRegistry)}.{nameof(SetResolver)} has already been called. It must be called only once during startup.");
        }

        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
    }

    /// <summary>
    /// Resolves a handler of type <typeparamref name="T"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown if <see cref="SetResolver"/> has not been called yet.
    /// </exception>
    public static T Resolve<T>() where T : class
    {
        Func<Type, object>? resolver = Volatile.Read(ref _resolver);
        return resolver is null
            ? throw new InvalidOperationException(
                $"{nameof(HandlerRegistry)} is not initialized. Call {nameof(SetResolver)} during application startup.")
            : (T)resolver(typeof(T));
    }
}
