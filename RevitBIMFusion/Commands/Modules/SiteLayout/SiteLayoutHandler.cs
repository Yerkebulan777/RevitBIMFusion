using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Microsoft.Extensions.Logging;

namespace RevitBIMFusion.Commands.Modules.SiteLayout;

[Command(CommandNames.SiteLayout)]
internal sealed class SiteLayoutHandler(ILogger<SiteLayoutHandler> logger) : ICommandHandler
{
    private readonly ILogger<SiteLayoutHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public Result Execute(CommandContext context)
    {
        UIDocument uidoc = context.UiDocument ?? throw new InvalidOperationException("UIDocument is not available");

        try
        {
            Document doc = uidoc.Document;

            _logger.LogInformation("Starting Site Layout command");

            TaskDialog.Show("Site Layout", $"Site Layout functionality would be implemented for {doc.Title}");

            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error executing Site Layout command");
            context.Message = ex.Message;
            return Result.Failed;
        }
    }
}
