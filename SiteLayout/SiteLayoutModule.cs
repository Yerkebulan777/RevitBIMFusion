using Microsoft.Extensions.DependencyInjection;
using SiteLayout.Commands;
using SiteLayout.Services;
using SiteLayout.ViewModels;
using SiteLayout.Views;

namespace SiteLayout;

public static class SiteLayoutModule
{
    public static void RegisterServices(IServiceCollection services)
    {
        // Register command handler
        _ = services.AddScoped<SiteLayoutHandler>();

        // Register services
        _ = services.AddTransient<MassCreationService>();
        _ = services.AddTransient<MassFamilyParameterizationService>();
        _ = services.AddTransient<SettingsService>();

        // Register View and ViewModel
        _ = services.AddTransient<SiteLayoutParametersViewModel>();
        _ = services.AddTransient<SiteLayoutParametersWindow>();
    }
}
