using CommonUtils.Commands;
using CommonUtils.Logging;
using ExportModule.Core;
using ExportModule.Infrastructure;
using ExportModule.Processors;
using ExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitBIMFusion.Infrastructure.Worker;
using System.IO;
using WorkerBridge.Commands;
using WorkerBridge.Core;

namespace RevitBIMFusion.Infrastructure;

/// <summary>
/// Создаёт синглтоны и резолвит хендлеры команд.
/// </summary>
public static class AppServices
{
    private static IBimTaskExecutor? _executor;
    private static bool _initialized;

    // ── Initialisation ──────────────────────────────────────────────────

    /// <summary>
    /// Строит граф объектов и настраивает файловый логгер. Вызывается один раз из Application.OnStartup() на UI-потоке.
    /// </summary>
    public static void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        ConfigureLogging();

        // ── 1. Leaf services (depend only on loggers) ──────────
        var sheetExportService = new SheetExportService(LoggerFactory.CreateLogger<SheetExportService>());
        var paperSizeManager = new PaperSizeManager(LoggerFactory.CreateLogger<PaperSizeManager>());

        // ── 2. Processors ──────────────────────────────────────
        var dwgProcessor = new DwgExportProcessor(
            LoggerFactory.CreateLogger<DwgExportProcessor>(),
            sheetExportService);

        var nwcViewService = new NwcViewService(LoggerFactory.CreateLogger<NwcViewService>());

        var nwcProcessor = new NwcExportProcessor(
            LoggerFactory.CreateLogger<NwcExportProcessor>(),
            nwcViewService);

        var pdfProcessor = new PrinterPdfProcessor(
            LoggerFactory.CreateLogger<PrinterPdfProcessor>(),
            sheetExportService,
            paperSizeManager);

        // ── 3. Coordinator ─────────────────────────────────────
        IExportProcessor[] processors = [dwgProcessor, nwcProcessor, pdfProcessor];
        var exportCoordinator = new ExportCoordinator(processors, LoggerFactory.CreateLogger<ExportCoordinator>());

        // ── 4. Executor (only caller is WorkerBridge) ──────────
        _executor = new TaskExecutor(exportCoordinator, LoggerFactory.CreateLogger<TaskExecutor>());

        // ── 5. Publish resolver LAST — only when everything is ready ─
        HandlerRegistry.SetResolver(ResolveHandlerType);

        // _initialized остаётся false при исключении выше — повторный вызов Initialize() может восстановиться.
        _initialized = true;
    }

    // ── Handler resolution ─────────────────────────────────────────────

    /// <summary>Резолвит хендлер по типу. Вызывается из HandlerRegistry.</summary>
    private static object ResolveHandlerType(Type type)
    {
        // ponytail: WorkerBridge is the only execution path. The three legacy
        // format handlers (PDF/DWG/NWC) are removed; those formats are still
        // exportable, but only when the Worker drives them through a TaskFile.
        return type == typeof(WorkerCommandHandler)
            ? (object)new WorkerCommandHandler(_executor!, LoggerFactory.CreateLogger<WorkerCommandHandler>())
            : throw new InvalidOperationException($"Unknown handler type: {type.Name}. Register it in {nameof(AppServices)}.{nameof(ResolveHandlerType)}.");
    }

    // ── Private helpers ────────────────────────────────────────────────

    private static void ConfigureLogging()
    {
        string documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string logDir = Path.Combine(documentsPath, "RevitBIMFusion");
        LogManager.Configure(logDir);
    }
}
