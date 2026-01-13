using Autodesk.Revit.UI;
using CommonUtils.Commands;
using ExampleModule.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ExampleModule.Commands;

public sealed class AboutCommandHandler(ILogger<AboutCommandHandler> logger) : ICommandHandler<AboutCommandHandler>
{
    public AboutCommandHandler() : this(NullLogger<AboutCommandHandler>.Instance)
    {
    }

    public static string CommandName => nameof(AboutCommandHandler);
    
    private readonly ILogger<AboutCommandHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public void Execute(CommandContext context)
    {
        try
        {
            _logger.LogInformation("Starting Example About command");

            AboutView window = context.ServiceProvider.GetRequiredService<AboutView>();

            _ = window.ShowDialog();

            context.Result = Result.Succeeded;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error executing Example About command");
            context.Message = ex.Message;
            context.Result = Result.Failed;
        }
    }
}
