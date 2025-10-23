using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Reflection;

namespace CommonUtils.Commands;

public static class CommandRegistrationExtensions
{
    public static IServiceCollection RegisterRevitCommandsFromAssembly(this IServiceCollection services, Assembly assembly)
    {
        if (assembly is null)
        {
            throw new ArgumentNullException(nameof(assembly));
        }

        // Регистрируем сам диспетчер как синглтон
        services.TryAddSingleton<ICommandDispatcher, CommandDispatcher>();
        services.TryAddSingleton<IRevitCommandCatalog, RevitCommandCatalog>();

        foreach (Type type in GetCandidateTypes(assembly))
        {
            RevitCommandAttribute attribute = type.GetCustomAttribute<RevitCommandAttribute>();

            if (attribute != null)
            {
                _ = services.AddTransient(type);
                _ = services.AddKeyedTransient(typeof(ICommandHandler), attribute.CommandId, type);
                // Регистрируем дескриптор, который будет собран в IEnumerable<CommandDescriptor> и передан в конструктор CommandDispatcher
                _ = services.AddSingleton(new CommandDescriptor(attribute.CommandId, type));
            }
        }

        return services;
    }

    private static IEnumerable<Type> GetCandidateTypes(Assembly assembly)
    {
        IEnumerable<Type> types;

        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types;
        }

        return types
            .Where(t => t is not null).Select(t => t!)
            .Where(t => !t.IsAbstract && !t.IsInterface && typeof(ICommandHandler).IsAssignableFrom(t));
    }
}