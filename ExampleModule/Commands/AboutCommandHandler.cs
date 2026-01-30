using Autodesk.Revit.UI;
using CommonUtils.Commands;
using ExampleModule.Views;
using Microsoft.Extensions.Logging;

namespace ExampleModule.Commands;

public sealed class AboutCommandHandler(ILogger<AboutCommandHandler> logger, AboutView aboutView) : ICommandHandler
{
    private readonly ILogger<AboutCommandHandler> _logger = EnsureNotNull(logger, nameof(logger));
    private readonly AboutView _aboutView = EnsureNotNull(aboutView, nameof(aboutView));

    private static T EnsureNotNull<T>(T value, string name) where T : class
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(value, name);
        return value;
    }

    public Result Execute(CommandContext context, out string message)
    {
        message = string.Empty;
        _logger.LogInformation("Starting Example About command");

        _ = _aboutView.ShowDialog();

        return Result.Succeeded;
    }
}
