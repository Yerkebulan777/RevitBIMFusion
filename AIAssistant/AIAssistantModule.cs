using Microsoft.Extensions.DependencyInjection;

namespace AIAssistant;

public static class AIAssistantModule
{
    public static void RegisterServices(IServiceCollection services)
    {
        // Views are registered by the host application
        // AIAssistant now only provides UI, business logic is in AIManager
    }
}
