using ApartmentCalculator;
using ApartmentCalculator.Model;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Microsoft.Extensions.Logging;

namespace RevitBIMFusion.Commands.Handlers;

[Command(CommandNames.Apartography)]
internal sealed class ApartographyCommandHandler : ICommandHandler
{
    private readonly ILogger<ApartographyCommandHandler> _logger;

    public ApartographyCommandHandler(ILogger<ApartographyCommandHandler> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Result Execute(CommandContext context)
    {
        try
        {
            _logger.LogInformation("Starting apartment analysis command");

            UIDocument uidoc = context.UiDocument 
                ?? throw new InvalidOperationException("UIDocument is not available");
            
            Document doc = uidoc.Document;

            BuildingAnalyzer analyzer = new(_logger);

            using Transaction trx = new(doc, "Apartment Analysis");
            trx.Start();

            List<RoomInfo> results = analyzer.Analyze(doc);

            _logger.LogInformation("Analysis completed. Found {Count} rooms", results.Count);

            trx.Commit();

            TaskDialog.Show("Apartment Analysis", 
                $"Analysis completed.\nRooms found: {results.Count}");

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
