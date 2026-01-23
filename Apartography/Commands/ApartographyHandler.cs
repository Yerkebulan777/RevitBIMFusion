using Apartography.Analyzers;
using Apartography.Model;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Apartography.Commands;

public sealed class ApartographyHandler(ILogger<ApartographyHandler> logger) : ICommandHandler
{
    private readonly ILogger<ApartographyHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public void Execute(CommandContext context, CommandResult result)
    {
        try
        {
            _logger.LogInformation("Starting apartment analysis");

            UIDocument? uidocNullable = context.UiDocument;

            if (uidocNullable is not null)
            {
                UIDocument uidoc = uidocNullable;

                Document doc = uidoc.Document;

                RoomAnalyzer analyzer = context.ServiceProvider.GetRequiredService<RoomAnalyzer>();

                List<RoomInfo> results = analyzer.Analyze(doc);

                _logger.LogInformation("Analysis completed successfully. Processed {RoomCount} rooms", results.Count);

                result.Result = Result.Succeeded;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Apartment analysis failed");
            result.Message = $"Analysis error: {ex.Message}";
            result.Result = Result.Failed;
        }
    }



}
