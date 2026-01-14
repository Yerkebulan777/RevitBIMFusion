using CommonUtils.Commands;
using CommonUtils.Modularity;
using Microsoft.Extensions.DependencyInjection;
using SiteLayout.Commands;
using SiteLayout.Services;
using SiteLayout.ViewModels;
using SiteLayout.Views;

namespace SiteLayout;

public sealed class SiteLayoutModule : IServiceModule
{
    public void RegisterServices(IServiceCollection services)
    {
        // Register command handlers
        services.AddKeyedScoped<ICommandHandler, SiteLayoutHandler>(nameof(SiteLayoutHandler));

        // Register services
        services.AddTransient<MassCreationService>();

        // Register View and ViewModel
        services.AddTransient<SiteLayoutViewModel>();
        services.AddTransient<SiteLayoutParametersWindow>();
    }
}
