using Microsoft.Extensions.DependencyInjection;
using System.IO;
using System.Reflection;

namespace RevitBIMFusion.Infrastructure.DependencyInjection;

/// <summary>
/// Extension methods for configuring services with enhanced DI capabilities using Scrutor
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Configures core services for the host
    /// </summary>
    public static IServiceCollection ConfigureServices(this IServiceCollection services)
    {
        if (services is null)
        {
            throw new ArgumentNullException(nameof(services));
        }

        return services.AddScrutorServices();
    }

    /// <summary>
    /// Configures data access services
    /// </summary>
    public static IServiceCollection ConfigureDataAccess(this IServiceCollection services)
    {
        if (services is null)
        {
            throw new ArgumentNullException(nameof(services));
        }

        return services;
    }

    /// <summary>
    /// Adds services using Scrutor for automatic registration and decoration
    /// </summary>
    public static IServiceCollection AddScrutorServices(this IServiceCollection services)
    {
        var binPath = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        var assemblies = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic &&
                        !string.IsNullOrEmpty(a.Location) &&
                        string.Equals(Path.GetDirectoryName(a.Location), binPath, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        // Use Scrutor to scan assemblies and register services by interface or convention
        services.Scan(scan => scan
            .FromAssemblies(assemblies)
            .AddClasses(classes => classes.Where(c =>
                (c.Name.EndsWith("Service") ||
                 c.Name.EndsWith("Provider") ||
                 c.Name.EndsWith("Repository")) &&
                c.Namespace?.StartsWith("Microsoft") != true &&
                c.Namespace?.StartsWith("System") != true &&
                c.Namespace?.StartsWith("Serilog") != true))
            .AsImplementedInterfaces()
            .WithScopedLifetime());

        // Register services by namespace convention
        services.Scan(scan => scan
            .FromAssemblies(assemblies)
            .AddClasses(classes => classes.Where(c =>
                c.Namespace?.Contains(".Services") == true))
            .AsSelf()
            .WithTransientLifetime());

        // Register services with attribute-based filtering
        services.Scan(scan => scan
            .FromAssemblies(assemblies)
            .AddClasses(classes => classes.WithAttribute<ServiceLifetimeAttribute>())
            .AsSelfWithInterfaces()
            .WithLifetime(ServiceLifetime.Scoped));

        return services;
    }
}

/// <summary>
/// Attribute to specify service lifetime for Scrutor auto-registration
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public class ServiceLifetimeAttribute : Attribute
{
    public ServiceLifetime Lifetime { get; }

    public ServiceLifetimeAttribute(ServiceLifetime lifetime)
    {
        Lifetime = lifetime;
    }
}
