using ExportModule.Commands;
using ExportModule.Core;
using ExportModule.Processors;
using ExportModule.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ExportModule;

public static class ExportModuleModule
{
    public static void RegisterServices(IServiceCollection services)
    {
        // Service layer
        services.AddTransient<DirectoryService>();
        services.AddTransient<SheetExportService>();

        // Processors
#if !REVIT2019
        services.AddTransient<IExportProcessor, PdfExportProcessor>();
        services.AddScoped<PdfExportCommandHandler>();
#endif
        services.AddTransient<IExportProcessor, DwgExportProcessor>();
        services.AddTransient<IExportProcessor, NwcExportProcessor>();

        // Orchestration
        services.AddTransient<ExportCoordinator>();
        services.AddScoped<DwgExportCommandHandler>();
        services.AddScoped<NwcExportCommandHandler>();
    }
}
