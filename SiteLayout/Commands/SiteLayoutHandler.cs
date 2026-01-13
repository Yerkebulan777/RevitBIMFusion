using Autodesk.Revit.UI;
using CommonUtils.Commands;
using CommonUtils.Compatibility;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SiteLayout.ViewModels;
using SiteLayout.Views;

namespace SiteLayout.Commands;

public sealed class SiteLayoutHandler(ILogger<SiteLayoutHandler> logger) : ICommandHandler<SiteLayoutHandler>
{
    public SiteLayoutHandler() : this(NullLogger<SiteLayoutHandler>.Instance)
    {
    }

    public static string CommandName => nameof(SiteLayoutHandler);
    
    private readonly ILogger<SiteLayoutHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public void Execute(CommandContext context)
    {
        Guard.ThrowIfNull(context?.ServiceProvider);

        try
        {
            _logger.LogInformation("Opening Site Layout module");

            SiteLayoutView window = context.ServiceProvider.GetRequiredService<SiteLayoutView>();

            InitializeViewModel(window, context.UiDocument);

            _ = window.ShowDialog();

            _logger.LogInformation("Site Layout module closed");

            context.Result = Result.Succeeded;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to execute Site Layout command");
            context.Message = $"Site Layout error: {ex.Message}";
            context.Result = Result.Failed;
        }
    }

    private void InitializeViewModel(SiteLayoutView window, UIDocument? uidoc)
    {
        Guard.ThrowIfNull(window);

        if (window.DataContext is not SiteLayoutViewModel viewModel)
        {
            return;
        }

        if (uidoc?.Document is null)
        {
            _logger.LogWarning("No active document available for Site Layout initialization");
            return;
        }

        viewModel.ProjectName = uidoc.Document.Title;

        _logger.LogDebug("Initialized Site Layout ViewModel for project: {ProjectName}", viewModel.ProjectName);
    }



}
