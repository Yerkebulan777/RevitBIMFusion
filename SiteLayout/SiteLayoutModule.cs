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
        _ = services.AddKeyedScoped<ICommandHandler, SiteLayoutHandler>(nameof(SiteLayoutHandler));
        _ = services.AddKeyedScoped<ICommandHandler, CreateParametricMassHandler>(nameof(CreateParametricMassHandler));

        // Register services
        _ = services.AddTransient<MassCreationService>();

        // Register View and ViewModel
        _ = services.AddTransient<SiteLayoutViewModel>();
        _ = services.AddTransient<SiteLayoutView>();
    }
}
