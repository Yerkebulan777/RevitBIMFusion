#nullable enable

namespace ApartmentCalculator.Pipeline;

public interface IAnalysisStage
{
    AnalysisContext Execute(AnalysisContext context);
}
