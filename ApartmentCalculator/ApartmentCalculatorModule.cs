#nullable enable

using ApartmentCalculator.Pipeline;
using CommonUtils.Modularity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ApartmentCalculator;

public sealed class ApartmentCalculatorModule : IRevitBIMFusionModule
{
    public void RegisterServices(IServiceCollection services)
    {
        _ = services.AddTransient<InitializationStage>();
        _ = services.AddTransient<LevelAnalysisStage>();
        _ = services.AddTransient<ResultProcessingStage>();

        _ = services.AddTransient<RoomAnalyzer>(sp =>
        {
            IAnalysisStage[] pipeline =
            [
                sp.GetRequiredService<InitializationStage>(),
                sp.GetRequiredService<LevelAnalysisStage>(),
                sp.GetRequiredService<ResultProcessingStage>()
            ];

            ILogger<RoomAnalyzer> logger = sp.GetRequiredService<ILogger<RoomAnalyzer>>();

            return new RoomAnalyzer(logger, pipeline);
        });
    }
}
