using ExportModule.Commands;
using ExportModule.Configuration;
using ExportModule.Core;
using ExportModule.Infrastructure;
using ExportModule.Processors;
using ExportModule.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ExportModule;

public static class ExportModuleModule
{
    public static void RegisterServices(IServiceCollection services)
    {
        // Configuration: PDF printer settings — values defined in code via PrinterPdfConfig defaults.
        _ = services.AddSingleton(new PrinterPdfConfig());

        // Service layer — stateless, safe as Singleton
        _ = services.AddSingleton<DirectoryService>();
        _ = services.AddSingleton<SheetExportService>();
        _ = services.AddSingleton<PdfMerger>();

        // M2.6 follow-up: per-group print setup + custom paper size management
        _ = services.AddSingleton<SheetFormatGrouper>();
        _ = services.AddSingleton<PrintSettingsManager>();
        _ = services.AddSingleton<CustomPaperSizeManager>();

        // Processors — stateless, Singleton to avoid captive-dependency issue
        // (BimTaskExecutor is Singleton and captures ExportCoordinator)
        _ = services.AddSingleton<IExportProcessor, PrinterPdfProcessor>();
        _ = services.AddSingleton<IExportProcessor, DwgExportProcessor>();
        _ = services.AddSingleton<IExportProcessor, NwcExportProcessor>();

        // Orchestration — Singleton to match BimTaskExecutor lifetime
        _ = services.AddSingleton<ExportCoordinator>();
        _ = services.AddScoped<PrinterPdfHandler>();
        _ = services.AddScoped<DwgHandler>();
        _ = services.AddScoped<NwcHandler>();
    }
}
