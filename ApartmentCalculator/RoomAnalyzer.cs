
using ApartmentCalculator.Model;
using ApartmentCalculator.Pipeline;
using Autodesk.Revit.DB;
using CommonUtils.Compatibility;
using Microsoft.Extensions.Logging;

namespace ApartmentCalculator;

public sealed class RoomAnalyzer
{
    private readonly ILogger _logger;
    private readonly IAnalysisStage[] _pipeline;

    public RoomAnalyzer(ILogger logger, IAnalysisStage[] pipeline)
    {
        Guard.ThrowIfNull(logger);
        Guard.ThrowIfNull(pipeline);

        _pipeline = pipeline;
        _logger = logger;
    }

    public List<RoomInfo> Analyze(Document doc)
    {
        Guard.ThrowIfNull(doc);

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
