#nullable enable

using ApartmentCalculator.Pipeline;
using CommonUtils.Modularity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ApartmentCalculator;

public sealed class ApartmentCalculatorModule : IServiceModule
{
    public void RegisterServices(IServiceCollection services)
    {
        _ = services.AddTransient<LevelAnalysisStage>();
        _ = services.AddTransient<InitializationStage>();
        _ = services.AddTransient<ResultProcessingStage>();

        _ = services.AddTransient<RoomAnalyzer>(sp =>
        {
            IAnalysisStage[] pipeline =
            [
                sp.GetRequiredService<LevelAnalysisStage>(),
                sp.GetRequiredService<InitializationStage>(),
                sp.GetRequiredService<ResultProcessingStage>(),
            ];

            ILogger<RoomAnalyzer> logger = sp.GetRequiredService<ILogger<RoomAnalyzer>>();

            return new RoomAnalyzer(logger, pipeline);
        });
    }
}
