using CommonUtils.Modularity;
using ExampleModule.Commands;
using ExampleModule.ViewModels;
using ExampleModule.Views;
using Microsoft.Extensions.DependencyInjection;

namespace ExampleModule;

public class ExampleModule : IServiceModule
{
    public void RegisterServices(IServiceCollection services)
    {
        // Register command handler
        _ = services.AddScoped<AboutCommandHandler>();

        // Register View and ViewModel
        _ = services.AddTransient<AboutViewModel>();
        _ = services.AddTransient<AboutView>();
    }
}
