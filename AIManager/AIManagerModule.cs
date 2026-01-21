using AIManager.Services;
using CommonUtils.Modularity;
using Microsoft.Extensions.DependencyInjection;

namespace AIManager;

public sealed class AIManagerModule : IServiceModule
{
    public void RegisterServices(IServiceCollection services)
    {
        services.AddSingleton<IModelManagerService, ModelManagerService>();
    }
}
