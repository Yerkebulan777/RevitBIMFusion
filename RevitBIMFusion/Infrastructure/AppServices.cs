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

/// <summary>Composition root. Создаёт синглтоны и резолвит хендлеры команд.</summary>
public static class AppServices
{
    // ── Singletons ──────────────────────────────────────────────────────
    private static IBimTaskExecutor? _executor;
    private static readonly object _initLock = new();
    private static int _initialized;

    // ── Initialisation ──────────────────────────────────────────────────

    /// <summary>Строит граф объектов и настраивает файловый логгер. Thread-safe.</summary>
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
            var sheetExportService = new SheetExportService(AppLoggerFactory.CreateLogger<SheetExportService>());
            var paperSizeManager = new PaperSizeManager(AppLoggerFactory.CreateLogger<PaperSizeManager>());

            // ── 2. Processors ──────────────────────────────────────
            var dwgProcessor = new DwgExportProcessor(
                AppLoggerFactory.CreateLogger<DwgExportProcessor>(),
                sheetExportService);

            var nwcProcessor = new NwcExportProcessor(
                AppLoggerFactory.CreateLogger<NwcExportProcessor>());

            var pdfProcessor = new PrinterPdfProcessor(
                AppLoggerFactory.CreateLogger<PrinterPdfProcessor>(),
                sheetExportService,
                paperSizeManager);

            // ── 3. Coordinator ─────────────────────────────────────
            IExportProcessor[] processors = [dwgProcessor, nwcProcessor, pdfProcessor];
            var exportCoordinator = new ExportCoordinator(processors, AppLoggerFactory.CreateLogger<ExportCoordinator>());

            // ── 4. Executor (only caller is WorkerBridge) ──────────
            _executor = new TaskExecutor(exportCoordinator, AppLoggerFactory.CreateLogger<TaskExecutor>());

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
            ? (object)new WorkerCommandHandler(_executor!, AppLoggerFactory.CreateLogger<WorkerCommandHandler>())
            : throw new InvalidOperationException($"Unknown handler type: {type.Name}. Register it in {nameof(AppServices)}.{nameof(ResolveHandlerType)}.");
    }

    // ── Private helpers ────────────────────────────────────────────────

    private static void ConfigureLogging()
    {
        string documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string logDir = Path.Combine(documentsPath, "RevitBIMFusion");

        // Single log file (RevitBIMFusion.log), reset on every host start.
        BimLogManager.Configure(logDir);
        BimLogManager.WriteBanner($"Session started | {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

        // DEBUG: min level = Debug | RELEASE: min level = Information
        bool isDebug = IsDebug();
        Microsoft.Extensions.Logging.LogLevel minLevel = isDebug
            ? Microsoft.Extensions.Logging.LogLevel.Debug
            : Microsoft.Extensions.Logging.LogLevel.Information;
        AppLoggerFactory.Initialize(writeToDebug: isDebug, minLevel: minLevel);

        HookUnhandledExceptions();
    }

    private static bool IsDebug() =>
#if DEBUG
        true;
#else
        return false;
#endif


    private static void HookUnhandledExceptions() => AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs args)
    {
        try
        {
            ILogger logger = AppLoggerFactory.CreateLogger("AppServices");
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
            // Last line of defence — file logger itself failed, fall back to Debug output.
            System.Diagnostics.Debug.WriteLine($"Logger failed during unhandled exception handling: {logEx}");
        }

        try
        {
            BimLogManager.Shutdown();
        }
        catch (Exception shutdownEx)
        {
            System.Diagnostics.Debug.WriteLine($"BimLogManager.Shutdown failed: {shutdownEx}");
        }
    }
}
