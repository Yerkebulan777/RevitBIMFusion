using CommonUtils.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace RevitBIMFusion.Commands;

public static class CommandServiceCollectionExtensions
{
    /// <summary>
    /// Registers dispatcher infrastructure services.
    /// </summary>
    public static IServiceCollection AddRevitCommandDispatcher(this IServiceCollection services)
    {
        services.TryAddSingleton<IErrorHandlerMiddleware, ErrorHandlerMiddleware>();
        services.TryAddSingleton<IRevitCommandCatalog, RevitCommandCatalog>();
        services.TryAddSingleton<ICommandDispatcher, CommandDispatcher>();
        return services;
    }
}
