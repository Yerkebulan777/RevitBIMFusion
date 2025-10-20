using Microsoft.Extensions.DependencyInjection;

namespace CommonUtils.Modularity;

public interface IRevitBIMFusionModule
{
    /// <summary>
    /// Register module-specific services.
    /// Use singleton for Revit integrations, scoped per request, and transient for factories.
    /// </summary>
    /// <param name="services">Service collection configured by the host.</param>
    void RegisterServices(IServiceCollection services);
}