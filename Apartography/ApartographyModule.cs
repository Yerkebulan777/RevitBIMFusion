using Apartography.Analyzers;
using Apartography.Commands;
using Apartography.Services;
using CommonUtils.Commands;
using CommonUtils.Modularity;
using Microsoft.Extensions.DependencyInjection;

namespace Apartography;

public sealed class ApartographyModule : IServiceModule
{
    public void RegisterServices(IServiceCollection services)
    {
        // Register command handler
        _ = services.AddKeyedScoped<ICommandHandler, ApartographyHandler>(nameof(ApartographyHandler));

        // Register services
        _ = services.AddTransient<RoomAnalyzer>();
        _ = services.AddTransient<DoorAnalyzer>();
        _ = services.AddTransient<WallAnalyzer>();
        _ = services.AddTransient<BoundaryAnalyzer>();
        _ = services.AddTransient<RoomGraphBuilder>();
        _ = services.AddTransient<RoomGroupingService>();
        _ = services.AddTransient<AreaCalculator>();
        _ = services.AddTransient<CorridorDetector>();
        _ = services.AddTransient<CorridorWeightCalculator>();
        _ = services.AddTransient<GroupClassifier>();
        _ = services.AddTransient<NumberingService>();
        _ = services.AddTransient<SpatialIndex>();
        _ = services.AddTransient<RoomMappingManager>();
        _ = services.AddTransient<RoomMappingServiceWrapper>();
    }
}
