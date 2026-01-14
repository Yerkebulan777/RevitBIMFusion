using CommonUtils.Compatibility;
using System.Collections.Concurrent;
using System.Reflection;

namespace CommonUtils.Commands;

public sealed class CommandRegistry
{
    private readonly ConcurrentDictionary<string, Type> _registry = new(StringComparer.Ordinal);

    public void Register<T>() where T : class, ICommandHandler, new()
    {
        PropertyInfo commandNameProperty = typeof(T).GetProperty("CommandName", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);

        string? commandName = commandNameProperty?.GetValue(null) as string;

        if (string.IsNullOrEmpty(commandName))
        {
            throw new InvalidOperationException($"Command name is not defined for '{typeof(T).FullName}'.");
        }

        if (!_registry.TryAdd(commandName, typeof(T)))
        {
            throw new InvalidOperationException($"Command handler for '{commandName}' is already registered.");
        }
    }

    public bool TryGetHandlerType(string commandName, out Type? handlerType)
    {
        Guard.ThrowIfNullOrEmpty(commandName);

        return _registry.TryGetValue(commandName, out handlerType);
    }
}
