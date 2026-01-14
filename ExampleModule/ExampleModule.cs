using CommonUtils.Commands;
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
        // Register the About command handler
        _ = services.AddKeyedScoped<ICommandHandler, AboutCommandHandler>(nameof(AboutCommandHandler));

        // Register View and ViewModel
        _ = services.AddTransient<AboutViewModel>();
        _ = services.AddTransient<AboutView>();
    }
}
