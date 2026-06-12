using ExportModule.Commands;
using Microsoft.Extensions.DependencyInjection;

namespace ExportModule;

public static class ExportModuleModule
{
    public static void RegisterServices(IServiceCollection services)
    {
        services.AddScoped<ExportModuleCommandHandler>();
    }
}
