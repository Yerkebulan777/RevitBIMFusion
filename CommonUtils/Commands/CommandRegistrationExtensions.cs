using CommonUtils.Compatibility;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Reflection;

namespace CommonUtils.Commands;

public static class CommandRegistrationExtensions
{
    /// <summary>
    /// Регистрирует все команды Revit (классы, отмеченные <see cref="CommandAttribute"/>) из указанной сборки.
    /// </summary>
    public static IServiceCollection RegisterRevitCommandsFromAssembly(this IServiceCollection services, Assembly assembly)
    {
        assembly.ThrowIfNull(nameof(assembly));

        services.TryAddSingleton<ICommandDispatcher, CommandDispatcher>();
        services.TryAddSingleton<IRevitCommandCatalog, RevitCommandCatalog>();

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
        CommandAttribute? attribute = type.GetCustomAttribute<CommandAttribute>();

        if (attribute is not null)
        {
            try
            {
                _ = services.AddTransient(type);
                _ = services.AddKeyedTransient(typeof(ICommandHandler), attribute.CommandName, type);
                _ = services.AddSingleton(new CommandDescriptor(attribute.CommandName, type));
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Failed to register command handler '{type.FullName}'", ex);
            }
        }
    }



}

