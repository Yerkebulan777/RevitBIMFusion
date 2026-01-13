using Autodesk.Revit.UI;
using CommonUtils.Commands;
using ExampleModule.Views;
using Microsoft.Extensions.DependencyInjection;

namespace ExampleModule.Commands;

public class AboutCommandHandler : ICommandHandler
{
    public Result Execute(CommandContext context)
    {
        // Resolve the view from the DI container scope
        // This will also inject the configured ViewModel
        AboutView window = context.ServiceProvider.GetRequiredService<AboutView>();

        // helper to set owner handles if we had access to RevitUtils.WindowHandle etc.
        // For now just show it.
        _ = window.ShowDialog();

        return Result.Succeeded;
    }
}
