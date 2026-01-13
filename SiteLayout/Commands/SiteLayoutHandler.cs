using Autodesk.Revit.UI;
using CommonUtils.Commands;
using CommonUtils.Compatibility;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SiteLayout.ViewModels;
using SiteLayout.Views;

namespace SiteLayout.Commands;

public sealed class SiteLayoutHandler(ILogger<SiteLayoutHandler> logger) : ICommandHandler<SiteLayoutHandler>
{
    private readonly ILogger<SiteLayoutHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    public static string CommandName => nameof(SiteLayoutHandler);
    public void Execute(CommandContext context)
    {
        Guard.ThrowIfNull(context);
        Guard.ThrowIfNull(context.UiDocument);
        Guard.ThrowIfNull(context.ServiceProvider);

        try
        {

            SiteLayoutView window = context.ServiceProvider.GetRequiredService<SiteLayoutView>();

            if (window.DataContext is SiteLayoutViewModel viewModel)
            {
                viewModel.ProjectName = context.UiDocument!.Document.Title;

                _logger.LogInformation("Opening Site Layout module");

                window.ShowDialog();
            }

            context.Result = Result.Succeeded;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to execute Site Layout command");
            context.Message = $"Site Layout error: {ex.Message}";
            context.Result = Result.Failed;
        }
    }



}
