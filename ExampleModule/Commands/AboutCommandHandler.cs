using Autodesk.Revit.UI;
using CommonUtils.Commands;
using ExampleModule.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ExampleModule.Commands;

public sealed class AboutCommandHandler(ILogger<AboutCommandHandler> logger) : ICommandHandler
{
    private readonly ILogger<AboutCommandHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public void Execute(CommandContext context, CommandResult result)
    {
        try
        {
            _logger.LogInformation("Starting Example About command");

            AboutView window = context.ServiceProvider.GetRequiredService<AboutView>();

            _ = window.ShowDialog();

            result.Result = Result.Succeeded;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error executing Example About command");
            result.Message = ex.Message;
            result.Result = Result.Failed;
        }
    }
}
