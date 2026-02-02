using Apartography.Analyzers;
using Apartography.Model;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Microsoft.Extensions.Logging;

namespace Apartography.Commands
{
    public sealed class ApartographyHandler(ILogger<ApartographyHandler> logger, RoomAnalyzer analyzer) : ICommandHandler
    {
        private readonly ILogger<ApartographyHandler> _logger = EnsureNotNull(logger, nameof(logger));
        private readonly RoomAnalyzer _analyzer = EnsureNotNull(analyzer, nameof(analyzer));

        private static T EnsureNotNull<T>(T value, string name) where T : class
        {
            CommonUtils.Guards.ArgumentNullException.ThrowIfNull(value, name);
            return value;
        }

        public Result Execute(CommandContext context, out string message)
        {
            message = string.Empty;

            _logger.LogInformation("Starting apartment analysis");

            UIDocument? uidoc = CommandContext.UiApplication.ActiveUIDocument;

            if (uidoc is not null)
            {
                Document doc = uidoc.Document;

                List<RoomInfo> results = _analyzer.Analyze(doc);

                _logger.LogInformation("Analysis completed successfully. Processed {RoomCount} rooms", results.Count);

                return Result.Succeeded;
            }

            message = "UI Document is null";
            return Result.Failed;
        }
    }
}
