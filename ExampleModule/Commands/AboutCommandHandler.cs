using Autodesk.Revit.UI;
using CommonUtils.Commands;
using ExampleModule.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ExampleModule.Commands;

internal sealed class AboutCommandHandler(ILogger<AboutCommandHandler> logger) : ICommandHandler
{
    public static string CommandName => $"{nameof(ExampleModule)}.{nameof(AboutCommandHandler)}";
    
    private readonly ILogger<AboutCommandHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public Result Execute(CommandContext context)
    {
        try
        {
            _logger.LogInformation("Starting Example About command");

            // Resolve the view from the DI container scope
            // This will also inject the configured ViewModel
            AboutView window = context.ServiceProvider.GetRequiredService<AboutView>();

            // helper to set owner handles if we had access to RevitUtils.WindowHandle etc.
            // For now just show it.
            _ = window.ShowDialog();

            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error executing Example About command");
            context.Message = ex.Message;
            return Result.Failed;
        }
    }
}
