using CommonUtils.Compatibility;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Reflection;

namespace CommonUtils.Commands;

public static class CommandRegistrationExtensions
{
    /// <summary>
    /// Регистрирует все команды Revit (классы, отмеченные) из указанной сборки.
    /// </summary>
    public static IServiceCollection RegisterRevitCommandsFromAssembly(this IServiceCollection services, Assembly assembly)
    {
        Guard.ThrowIfNull(assembly);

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
        // Get the static CommandName property from the type
        var commandNameProperty = type.GetProperty("CommandName", BindingFlags.Public | BindingFlags.Static);
        
        if (commandNameProperty is not null && commandNameProperty.PropertyType == typeof(string))
        {
            try
            {
                string? commandName = commandNameProperty.GetValue(null) as string;
                
                if (!string.IsNullOrEmpty(commandName))
                {
                    _ = services.AddTransient(type);
                    _ = services.AddKeyedTransient(typeof(ICommandHandler), commandName, type);
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Failed to register command handler '{type.FullName}'", ex);
            }
        }
    }
}

