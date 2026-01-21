using Microsoft.Extensions.DependencyInjection;
using Polyfills;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System;
using System.Reflection;

namespace CommonUtils.Commands;

public static class CommandRegistrationExtensions
{
    /// <summary>
    /// Регистрирует все команды Revit (классы, отмеченные) из указанной сборки.
    /// </summary>
    public static IServiceCollection RegisterRevitCommandsFromAssembly(this IServiceCollection services, Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        services.TryAddSingleton<ICommandDispatcher, CommandDispatcher>();

        foreach (Type? item in GetCandidateTypes(assembly))
        {
            if (item is not null && item.IsClass && typeof(ICommandHandler).IsAssignableFrom(item))
            {
                RegisterCommandType(services, item);
            }
        }

        return services;
    }

    /// <summary>
    /// Получает все типы-кандидаты из сборки.
    /// </summary>
    private static IEnumerable<Type> GetCandidateTypes(Assembly assembly)
    {
        IEnumerable<Type> types;

        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types.Where(t => t is not null)!;
        }

        return types.Where(t => t is not null);
    }

    /// <summary>
    /// Регистрирует один элемент команды в коллекции служб.
    /// </summary>
    private static void RegisterCommandType(IServiceCollection services, Type type)
    {
        try
        {
            string commandName = type.Name;

            _ = services.AddTransient(type);
            _ = services.AddKeyedTransient(typeof(ICommandHandler), commandName, type);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Failed to register command handler '{type.FullName}'", ex);
        }
    }
}

