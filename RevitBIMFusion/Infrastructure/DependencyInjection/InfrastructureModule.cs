using Microsoft.Extensions.DependencyInjection;

namespace RevitBIMFusion.Infrastructure.DependencyInjection;

/// <summary>
/// Registers shared infrastructure services for the add-in.
/// </summary>
public static class InfrastructureModule
{
    public static void RegisterServices(IServiceCollection services)
    {
        _ = services.ConfigureServices();
        _ = services.ConfigureDataAccess();
    }
}
