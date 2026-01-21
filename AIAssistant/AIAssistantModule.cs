using CommonUtils.Modularity;
using Microsoft.Extensions.DependencyInjection;

namespace AIAssistant;

public sealed class AIAssistantModule : IServiceModule
{
    public void RegisterServices(IServiceCollection services)
    {
        // Views are registered by the host application
        // AIAssistant now only provides UI, business logic is in AIManager
    }
}
