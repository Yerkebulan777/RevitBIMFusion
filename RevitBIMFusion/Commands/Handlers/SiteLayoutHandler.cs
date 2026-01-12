using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Microsoft.Extensions.Logging;

namespace RevitBIMFusion.Commands.Handlers;

[Command(CommandNames.SiteLayout)]
internal sealed class SiteLayoutHandler(ILogger<SiteLayoutHandler> logger) : ICommandHandler
{
    private readonly ILogger<SiteLayoutHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public Result Execute(CommandContext context)
    {
        UIDocument uidoc = context.UiDocument ?? throw new InvalidOperationException("UIDocument is not available");

        try
        {
            _logger.LogInformation("Starting Site Layout command");

            Document doc = uidoc.Document;

            using Transaction trx = new(doc, "Site Layout");
            trx.Start();

            // TODO: Refine Site Layout Logic
            // For now, we just acknowledge the command execution.

            Thread.Sleep(1000);
            
            trx.Commit();

            TaskDialog.Show("Site Layout", "Site Layout command executed successfully.");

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
