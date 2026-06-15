using ExportModule.Commands;
using ExportModule.Core;
using ExportModule.Processors;
using Microsoft.Extensions.DependencyInjection;

namespace ExportModule;

public static class ExportModuleModule
{
    public static void RegisterServices(IServiceCollection services)
    {
#if !REVIT2019
        services.AddTransient<IExportProcessor, PdfExportProcessor>();
#endif
        services.AddTransient<IExportProcessor, DwgExportProcessor>();
        services.AddTransient<IExportProcessor, NwcExportProcessor>();
        services.AddTransient<ExportCoordinator>();
        services.AddScoped<ExportModuleCommandHandler>();
    }
}
