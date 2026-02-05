using AIManager.Services;
using Microsoft.Extensions.DependencyInjection;

namespace AIManager;

public static class AIManagerModule
{
    public static void RegisterServices(IServiceCollection services)
    {
        _ = services.AddSingleton<IModelManagerService, ModelManagerService>();
    }
}
