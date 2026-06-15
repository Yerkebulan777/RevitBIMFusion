using Microsoft.Extensions.DependencyInjection;
using WorkerBridge.Commands;

namespace WorkerBridge;

public static class WorkerBridgeModule
{
    public static void RegisterServices(IServiceCollection services)
    {
        services.AddScoped<WorkerCommandHandler>();
    }
}
