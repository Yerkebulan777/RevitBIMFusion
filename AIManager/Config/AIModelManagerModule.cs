using AIModelManager.Config;
using Microsoft.Extensions.DependencyInjection;
using RevitBIMFusion.Infrastructure;

namespace AIManager.Config;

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
