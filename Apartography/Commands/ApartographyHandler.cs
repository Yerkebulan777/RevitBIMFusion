using Apartography.Analyzers;
using Apartography.Model;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using CommonUtils.Compatibility;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Apartography.Commands;

public sealed class ApartographyHandler(ILogger<ApartographyHandler> logger) : ICommandHandler
{
    private readonly ILogger<ApartographyHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public const string CommandName = nameof(ApartographyHandler);

    string ICommandHandler.CommandName => CommandName;

    public void Execute(CommandContext context)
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

                List<RoomInfo> results = ExecuteAnalysis(doc, analyzer);

                _logger.LogInformation("Analysis completed successfully. Processed {RoomCount} rooms", results.Count);

                context.Result = Result.Succeeded;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Apartment analysis failed");
            context.Message = $"Analysis error: {ex.Message}";
            context.Result = Result.Failed;
        }
    }

    private List<RoomInfo> ExecuteAnalysis(Document doc, RoomAnalyzer analyzer)
    {
        Guard.ThrowIfNull(doc);
        Guard.ThrowIfNull(analyzer);

        using Transaction transaction = new(doc, "Apartment Analysis");

        _ = transaction.Start();

        try
        {
            List<RoomInfo> results = analyzer.Analyze(doc);

            _ = transaction.Commit();

            return results;
        }
        catch
        {
            if (transaction.GetStatus() == TransactionStatus.Started)
            {
                _ = transaction.RollBack();
            }

            throw;
        }
    }
}
