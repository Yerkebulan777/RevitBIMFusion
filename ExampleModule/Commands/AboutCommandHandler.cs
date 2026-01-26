using Autodesk.Revit.UI;
using CommonUtils.Commands;
using ExampleModule.Views;
using Microsoft.Extensions.Logging;

namespace ExampleModule.Commands;

public sealed class AboutCommandHandler(ILogger<AboutCommandHandler> logger, AboutView aboutView) : ICommandHandler
{
    private readonly ILogger<AboutCommandHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    private readonly AboutView _aboutView = aboutView ?? throw new ArgumentNullException(nameof(aboutView));

    public Result Execute(CommandContext context, out string message)
    {
        message = string.Empty;
        _logger.LogInformation("Starting Example About command");

        _ = _aboutView.ShowDialog();

        return Result.Succeeded;
    }
}
