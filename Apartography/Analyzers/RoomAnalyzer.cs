using Apartography.Model;
using Apartography.Pipeline;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace Apartography.Analyzers
{
    public sealed class RoomAnalyzer(ILogger logger, IAnalysisStage[] pipeline)
    {
        private readonly IAnalysisStage[] _pipeline = pipeline;
        private readonly ILogger _logger = logger;

        public List<RoomInfo> Analyze(Document doc)
        {
            CommonUtils.Guards.ArgumentNullException.ThrowIfNull(doc, nameof(doc));

            AnalysisContext context = new()
            {
                Document = doc,
                Logger = _logger
            };

            foreach (IAnalysisStage stage in _pipeline)
            {
                context = stage.Execute(context);
            }

            return context.FinalResults;
        }
    }
}
