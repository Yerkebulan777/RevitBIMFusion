#nullable enable

namespace Apartography.Pipeline;

public interface IAnalysisStage
{
    AnalysisContext Execute(AnalysisContext context);
}
