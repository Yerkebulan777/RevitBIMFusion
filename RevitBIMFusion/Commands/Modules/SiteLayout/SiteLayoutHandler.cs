using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SiteLayout.Views;

namespace RevitBIMFusion.Commands.Modules.SiteLayout;

[Command(CommandNames.SiteLayout)]
internal sealed class SiteLayoutHandler(ILogger<SiteLayoutHandler> logger) : ICommandHandler
{
    private readonly ILogger<SiteLayoutHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public Result Execute(CommandContext context)
    {
        try
        {
            _logger.LogInformation("Starting Site Layout command");

            // Resolve the view from the DI container scope
            SiteLayoutView window = context.ServiceProvider.GetRequiredService<SiteLayoutView>();

            // Initialize ViewModel with current document info if needed
            if (window.DataContext is global::SiteLayout.ViewModels.SiteLayoutViewModel viewModel)
            {
                UIDocument? uidoc = context.UiDocument;
                if (uidoc?.Document != null)
                {
                    viewModel.ProjectName = uidoc.Document.Title;
                }
            }

            _ = window.ShowDialog();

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
