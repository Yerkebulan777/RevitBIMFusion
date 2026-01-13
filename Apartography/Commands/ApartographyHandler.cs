using Apartography.Model;
using Apartography.Analyzers;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using CommonUtils.Compatibility;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Apartography.Commands;

internal sealed class ApartographyHandler(ILogger<ApartographyHandler> logger) : ICommandHandler
{
    public static string CommandName => $"{nameof(Apartography)}.{nameof(ApartographyHandler)}";
    
    private readonly ILogger<ApartographyHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public Result Execute(CommandContext context)
    {
        Guard.ThrowIfNull(context);
        Guard.ThrowIfNull(context.UiDocument);
        Guard.ThrowIfNull(context.ServiceProvider);

        try
        {
            _logger.LogInformation("Starting apartment analysis");

            UIDocument uidoc = context.UiDocument;
            Document doc = uidoc.Document;

            if (doc.IsFamilyDocument)
            {
                string message = "Apartment analysis is only available for project documents";
                _logger.LogWarning(message);
                context.Message = message;
                return Result.Cancelled;
            }

            RoomAnalyzer analyzer = context.ServiceProvider.GetRequiredService<RoomAnalyzer>();
            List<RoomInfo> results = ExecuteAnalysis(doc, analyzer);

            _logger.LogInformation("Analysis completed successfully. Processed {RoomCount} rooms", results.Count);

            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Apartment analysis failed");
            context.Message = $"Analysis error: {ex.Message}";
            return Result.Failed;
        }
    }

    private List<RoomInfo> ExecuteAnalysis(Document doc, RoomAnalyzer analyzer)
    {
        Guard.ThrowIfNull(doc);
        Guard.ThrowIfNull(analyzer);

        using Transaction transaction = new(doc, "Apartment Analysis");

        transaction.Start();

        try
        {
            List<RoomInfo> results = analyzer.Analyze(doc);

            transaction.Commit();

            return results;
        }
        catch
        {
            if (transaction.GetStatus() == TransactionStatus.Started)
            {
                transaction.RollBack();
            }

            throw;
        }
    }
}
