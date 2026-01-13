using Apartography.Commands;
using Apartography.Analyzers;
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
        services.AddKeyedScoped<ICommandHandler, ApartographyHandler>(CommandNames.Apartography);

        // Register services
        services.AddTransient<RoomAnalyzer>();
        services.AddTransient<RoomGraphBuilder>();
        services.AddTransient<RoomGroupingService>();
        services.AddTransient<DoorAnalyzer>();
        services.AddTransient<WallAnalyzer>();
        services.AddTransient<BoundaryAnalyzer>();
        services.AddTransient<AreaCalculator>();
        services.AddTransient<CorridorDetector>();
        services.AddTransient<CorridorWeightCalculator>();
        services.AddTransient<GroupClassifier>();
        services.AddTransient<NumberingService>();
        services.AddTransient<SpatialIndex>();
        services.AddTransient<RoomMappingManager>();
        services.AddTransient<RoomMappingServiceWrapper>();
    }
}
