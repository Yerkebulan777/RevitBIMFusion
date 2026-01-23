using CommonUtils.Commands;
using CommonUtils.Modularity;
using Microsoft.Extensions.DependencyInjection;

namespace RevitBIMFusion.Infrastructure.DependencyInjection
{
    /// <summary>
    /// Registers shared infrastructure services for the add-in.
    /// </summary>
    public sealed class InfrastructureModule : IServiceModule
    {
        public void RegisterServices(IServiceCollection services)
        {
            _ = services.ConfigureServices();
            _ = services.ConfigureDataAccess();
            _ = services.AddSingleton<CommandDispatcher>();
        }
    }
}
