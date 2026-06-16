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

        // Service layer — stateless, safe as Singleton
        services.AddSingleton<DirectoryService>();
        services.AddSingleton<SheetExportService>();
        services.AddSingleton<PdfMerger>();

        // Processors — stateless, Singleton to avoid captive-dependency issue
        // (BimTaskExecutor is Singleton and captures ExportCoordinator)
        services.AddSingleton<IExportProcessor, PrinterPdfProcessor>();
        services.AddSingleton<IExportProcessor, DwgExportProcessor>();
        services.AddSingleton<IExportProcessor, NwcExportProcessor>();

        // Orchestration — Singleton to match BimTaskExecutor lifetime
        services.AddSingleton<ExportCoordinator>();
        services.AddScoped<PrinterPdfHandler>();
        services.AddScoped<DwgHandler>();
        services.AddScoped<NwcHandler>();
    }
}
