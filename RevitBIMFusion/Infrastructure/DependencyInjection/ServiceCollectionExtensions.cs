using Microsoft.Extensions.DependencyInjection;

namespace RevitBIMFusion.Infrastructure.DependencyInjection;

/// <summary>
/// Extension methods for configuring services.
/// Ранее использовал Scrutor для auto-registration, но все классы,
/// подходящие под критерии (suffix Service/Provider/Repository, .Services namespace,
/// ServiceLifetimeAttribute), оказались static или отсутствовали.
/// Вся DI-регистрация теперь явная: в <c>XxxModule.RegisterServices</c>.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Расширяемая точка для глобальной конфигурации сервисов.
    /// На данный момент не выполняет никаких действий — зарезервирована
    /// для будущих cross-module registrations.
    /// </summary>
    public static IServiceCollection ConfigureServices(this IServiceCollection services)
    {
        if (services is null)
        {
            throw new ArgumentNullException(nameof(services));
        }

        return services;
    }

    /// <summary>
    /// Расширяемая точка для конфигурации доступа к данным.
    /// Зарезервирована для будущих DbContext/репозиториев.
    /// </summary>
    public static IServiceCollection ConfigureDataAccess(this IServiceCollection services)
    {
        if (services is null)
        {
            throw new ArgumentNullException(nameof(services));
        }

        return services;
    }
}
