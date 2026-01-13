#nullable enable
using System;
using System.Collections.Concurrent;

namespace CommonUtils.Commands;

public sealed class CommandRegistry
{
    private readonly ConcurrentDictionary<string, Type> _registry = new(StringComparer.Ordinal);

    public void Register<T>() where T : class, ICommandHandler<T>, new()
    {
        string commandName = T.CommandName ?? throw new InvalidOperationException($"Command name is not defined for '{typeof(T).FullName}'.");

        if (!_registry.TryAdd(commandName, typeof(T)))
        {
            throw new InvalidOperationException($"Command handler for '{commandName}' is already registered.");
        }
    }

    public bool TryGetHandlerType(string commandName, out Type? handlerType)
    {
        ArgumentException.ThrowIfNullOrEmpty(commandName);
        return _registry.TryGetValue(commandName, out handlerType);
    }
}
