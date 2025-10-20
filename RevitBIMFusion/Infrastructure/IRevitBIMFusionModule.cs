using Microsoft.Extensions.DependencyInjection;

namespace RevitBIMFusion.Infrastructure
{
    public interface IRevitBoostModule
    {
        /// <summary>
        /// Register module-specific services.
        /// Use singleton for Revit integrations, scoped per request, and transient for factories.
        /// </summary>
        void RegisterServices(IServiceCollection services);
    }
}