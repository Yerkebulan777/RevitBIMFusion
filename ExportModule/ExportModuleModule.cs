using ExportModule.Commands;
using ExportModule.Configuration;
using ExportModule.Core;
using ExportModule.Processors;
using ExportModule.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ExportModule;

public static class ExportModuleModule
{
    public static void RegisterServices(IServiceCollection services)
    {
        // Configuration (M2.6): PDF printer settings — values defined in code via PrinterPdfConfig defaults.
        services.AddSingleton(new PrinterPdfConfig());

        // Service layer
        services.AddTransient<DirectoryService>();
        services.AddTransient<SheetExportService>();
        services.AddTransient<PdfMerger>();

        // Processors
        services.AddTransient<IExportProcessor, PrinterPdfProcessor>();
        services.AddTransient<IExportProcessor, DwgExportProcessor>();
        services.AddTransient<IExportProcessor, NwcExportProcessor>();

        // Orchestration
        services.AddTransient<ExportCoordinator>();
        services.AddScoped<PrinterPdfHandler>();
        services.AddScoped<DwgHandler>();
        services.AddScoped<NwcHandler>();
    }
}
