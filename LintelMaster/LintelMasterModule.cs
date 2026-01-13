using CommonUtils.Modularity;
using Microsoft.Extensions.DependencyInjection;

namespace LintelMaster;

public sealed class LintelMasterModule : IServiceModule
{
    public void RegisterServices(IServiceCollection services)
    {
        services.AddTransient<LintelManager>();
    }
}
