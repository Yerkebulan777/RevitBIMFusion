using CommonUtils.Commands;
using CommonUtils.Modularity;
using Microsoft.Extensions.DependencyInjection;
using ExportModule.Commands;

namespace ExportModule.Config;

public sealed class ExportModuleModule : IRevitBIMFusionModule
{
    public void RegisterServices(IServiceCollection services)
    {
        _ = services.RegisterRevitCommandsFromAssembly(typeof(ExportModuleCommandHandler).Assembly);
    }
}
