using AIManager.Services;
using CommonUtils.Modularity;
using Microsoft.Extensions.DependencyInjection;

namespace AIManager;

public sealed class AIManagerModule : IServiceModule
{
    public void RegisterServices(IServiceCollection services)
    {
        _ = services.AddSingleton<IModelManagerService, ModelManagerService>();
    }
}
