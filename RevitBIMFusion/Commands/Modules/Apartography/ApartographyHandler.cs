using ApartmentCalculator;
using ApartmentCalculator.Model;
using ApartmentCalculator.ViewModels;
using ApartmentCalculator.Views;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace RevitBIMFusion.Commands.Modules.Apartography;

[Command(CommandNames.Apartography)]
internal sealed class ApartographyHandler(ILogger<ApartographyHandler> logger) : ICommandHandler
{
    private readonly ILogger<ApartographyHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public Result Execute(CommandContext context)
    {
        UIDocument uidoc = context.UiDocument ?? throw new InvalidOperationException("UIDocument is not available");

        try
        {
            _logger.LogInformation("Starting apartment analysis command");

            Document doc = uidoc.Document;

            RoomAnalyzer analyzer = context.ServiceProvider.GetRequiredService<RoomAnalyzer>();

            List<RoomInfo> results;

            using (Transaction trx = new(doc, "Apartment Analysis"))
            {
                trx.Start();

                results = analyzer.Analyze(doc);

                _logger.LogInformation("Analysis completed. Found {Count} rooms", results.Count);

                trx.Commit();
            }

            // Resolve the view from the DI container scope
            ApartographyView window = context.ServiceProvider.GetRequiredService<ApartographyView>();

            // Pass analysis results to ViewModel
            if (window.DataContext is ApartographyViewModel viewModel)
            {
                viewModel.ProjectName = doc.Title;
                viewModel.SetAnalysisResults(results);
            }

            _ = window.ShowDialog();

            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error executing apartment analysis command");
            context.Message = ex.Message;
            return Result.Failed;
        }
    }
}
