using AIModelManager.Config;
using CommonUtils.Modularity;
using Microsoft.Extensions.DependencyInjection;

namespace AIlManager.Config;

/// <summary>
/// Registers services required by the AI Model Manager feature set.
/// </summary>
public sealed class AIModelManagerModule : IRevitBoostModule
{
    public void RegisterServices(IServiceCollection services)
    {
        _ = services.AddAIModelManager();
    }
}
