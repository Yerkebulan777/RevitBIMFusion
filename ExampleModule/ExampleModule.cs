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
        services.AddKeyedScoped<ICommandHandler, AboutCommandHandler>(ExampleCommandNames.About);

        // Register View and ViewModel
        services.AddTransient<AboutViewModel>();
        services.AddTransient<AboutView>();
    }
}

public static class ExampleCommandNames
{
    public const string About = "ExampleModule.About";
}
