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
    private sealed class LogCategory
    {
    }

    // ── Singletons ──────────────────────────────────────────────────────

    private static IBimTaskExecutor? _executor;
    private static readonly object _initLock = new();
    private static int _initialized;

    // ── Initialisation ──────────────────────────────────────────────────

    /// <summary>
    /// Строит граф объектов и настраивает файловый логгер. Thread-safe.
    /// </summary>
    public static void Initialize()
    {
        if (Volatile.Read(ref _initialized) != 0)
        {
            return;
        }

        lock (_initLock)
        {
            if (_initialized != 0)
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

            // _initialized остаётся 0 при исключении выше — retry (OnStartup rollback + reload) может восстановиться.
            Volatile.Write(ref _initialized, 1);
        }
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
        HookUnhandledExceptions();
    }

    private static void HookUnhandledExceptions() => AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs args)
    {
        try
        {
            ILogger<LogCategory> logger = LoggerFactory.CreateLogger<LogCategory>();

            if (args.ExceptionObject is Exception ex)
            {
                logger.LogCritical(ex, "Domain unhandled exception");
            }
            else
            {
                logger.LogCritical("Domain unhandled exception: {ExceptionObject}", args.ExceptionObject);
            }
        }
        catch (Exception logEx)
        {
            // Последняя линия защиты - сам файл-логгер не сработал, возвращайтесь к выходу Debug.
            System.Diagnostics.Debug.WriteLine($"Logger failed during unhandled exception handling: {logEx}");
        }

        try
        {
            LogManager.Shutdown();
        }
        catch (Exception shutdownEx)
        {
            System.Diagnostics.Debug.WriteLine($"LogManager.Shutdown failed: {shutdownEx}");
        }
    }


}
