using CommonUtils.Modularity;
using Microsoft.Extensions.DependencyInjection;

namespace LevelAssignment;

public sealed class LevelAssignmentModule : IServiceModule
{
    public void RegisterServices(IServiceCollection services)
    {
        // Services requiring Revit Document context are typically created purely per command or via a factory
        // services.AddTransient<AssignmentProcessor>(); 
    }
}
