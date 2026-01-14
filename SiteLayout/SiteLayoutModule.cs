using CommonUtils.Commands;
using CommonUtils.Modularity;
using Microsoft.Extensions.DependencyInjection;
using SiteLayout.Commands;
using SiteLayout.ViewModels;
using SiteLayout.Views;

namespace SiteLayout;

public sealed class SiteLayoutModule : IServiceModule
{
    public void RegisterServices(IServiceCollection services)
    {
        // Register command handler
        services.AddKeyedScoped<ICommandHandler, SiteLayoutHandler>(nameof(SiteLayoutHandler));

        // Register View and ViewModel
        services.AddTransient<SiteLayoutViewModel>();
        services.AddTransient<SiteLayoutView>();
    }
}
