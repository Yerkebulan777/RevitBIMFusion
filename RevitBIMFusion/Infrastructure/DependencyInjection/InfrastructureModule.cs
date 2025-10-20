using CommonUtils.Modularity;
using Microsoft.Extensions.DependencyInjection;
using RevitBIMFusion.Infrastructure.DependencyInjection;

namespace RevitBIMFusion.Infrastructure.DependencyInjection;

/// <summary>
/// Registers shared infrastructure services for the add-in.
/// </summary>
public sealed class InfrastructureModule : IRevitBIMFusionModule
{
    public void RegisterServices(IServiceCollection services)
    {
        _ = services.ConfigureServices();
        _ = services.ConfigureDataAccess();
    }
}
