using CommonUtils.Modularity;
using Microsoft.Extensions.DependencyInjection;

namespace AIAssistant;

public sealed class AIAssistantModule : IServiceModule
{
    public void RegisterServices(IServiceCollection services)
    {
        _ = services.AddSingleton<AIAssistant>();
    }
}
