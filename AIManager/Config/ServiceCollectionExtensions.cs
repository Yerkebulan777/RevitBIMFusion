using AIlManager.Services;
using AIModelManager.Services;
using Microsoft.Extensions.DependencyInjection;

namespace AIModelManager.Config
{
    public static class ServiceCollectionExtensions
    {
        /// <summary>
        /// Register AIModelManager services with dependency injection container
        /// </summary>
        public static IServiceCollection AddAIModelManager(this IServiceCollection services)
        {
            // Register the main service as singleton
            _ = services.AddSingleton<IModelManagerService, ModelManagerService>();

            return services;
        }
    }
}
