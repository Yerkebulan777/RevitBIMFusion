using CommonUtils.Modularity;
using Microsoft.Extensions.DependencyInjection;
using SiteLayout.ViewModels;
using SiteLayout.Views;

namespace SiteLayout;

public sealed class SiteLayoutModule : IServiceModule
{
    public void RegisterServices(IServiceCollection services)
    {
        // Register View and ViewModel
        services.AddTransient<SiteLayoutViewModel>();
        services.AddTransient<SiteLayoutView>();
    }
}
