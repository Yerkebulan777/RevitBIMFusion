using CommonUtils.Commands;
using CommonUtils.Modularity;
using Microsoft.Extensions.DependencyInjection;
using ExportModule.Commands;

namespace ExportModule.Config;

public sealed class ExportModuleModule : IServiceModule
{
    public void RegisterServices(IServiceCollection services)
    {
        _ = services.AddKeyedScoped<ICommandHandler, ExportModuleCommandHandler>(nameof(ExportModuleCommandHandler));
    }
}
