using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SiteLayout.Analysis;
using SiteLayout.Model;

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

            SiteAnalyzer analyzer = context.Services.GetRequiredService<SiteAnalyzer>();

            // Check if document has site elements
            if (!analyzer.CanAnalyze(doc))
            {
                _logger.LogWarning("Document does not contain site elements suitable for analysis");
                TaskDialog.Show("Site Layout",
                    "No site elements found in the current document.\n\n" +
                    "Please ensure the document contains at least one of the following:\n" +
                    "• Topography surfaces\n" +
                    "• Building pads\n" +
                    "• Property lines");
                return Result.Succeeded;
            }

            // Get element summary first
            Dictionary<string, int> summary = analyzer.GetSiteElementSummary(doc);
            _logger.LogInformation("Site element summary: {Summary}",
                string.Join(", ", summary.Select(kvp => $"{kvp.Key}: {kvp.Value}")));

            using Transaction trx = new(doc, "Site Layout Analysis");
            trx.Start();

            // Perform full analysis
            SiteAnalysisResult result = analyzer.Analyze(doc);

            trx.Commit();

            // Display results
            if (result.IsSuccessful)
            {
                _logger.LogInformation("Site Layout analysis completed successfully");

                string summaryReport = result.GenerateSummary();

                TaskDialog dialog = new("Site Layout Analysis Results")
                {
                    MainInstruction = "Site Layout Analysis Completed",
                    MainContent = $"Site Area: {result.TotalSiteArea:N2} m²\n" +
                                  $"Building Footprint: {result.TotalBuildingFootprint:N2} m²\n" +
                                  $"Site Coverage: {result.SiteCoverageRatio * 100:N1}%\n" +
                                  $"Floor Area Ratio (FAR): {result.FloorAreaRatio:N2}\n\n" +
                                  $"Buildings: {result.BuildingCount}\n" +
                                  $"Topography Surfaces: {result.TopographyCount}\n" +
                                  $"Building Pads: {result.BuildingPadCount}\n" +
                                  $"Site Components: {result.SiteComponentCount}\n" +
                                  $"Property Lines: {result.PropertyLineCount}",
                    ExpandedContent = summaryReport
                };

                if (result.Warnings.Count > 0)
                {
                    dialog.FooterText = $"⚠ {result.Warnings.Count} warning(s) occurred during analysis.";
                }

                dialog.Show();
            }
            else
            {
                _logger.LogWarning("Site Layout analysis completed with errors");

                string errorDetails = string.Join("\n", result.Errors);

                TaskDialog.Show("Site Layout Analysis",
                    $"Analysis completed with errors:\n\n{errorDetails}");
            }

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
