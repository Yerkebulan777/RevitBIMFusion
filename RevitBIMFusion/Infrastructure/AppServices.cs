using CommonUtils.Commands;
using CommonUtils.Logging;
using ExportModule.Core;
using ExportModule.Infrastructure;
using ExportModule.Processors;
using ExportModule.Services;
using RevitBIMFusion.Infrastructure.Worker;
using System.IO;
using WorkerBridge.Commands;
using WorkerBridge.Core;

namespace RevitBIMFusion.Infrastructure;

/// <summary>Composition root. Создаёт синглтоны и резолвит хендлеры команд.</summary>
public static class AppServices
{
    // ── Singletons ──────────────────────────────────────────────────────
    private static DirectoryService? _directoryService;
    private static SheetExportService? _sheetExportService;
    private static PrintSettingsManager? _printSettingsManager;
    private static SheetFormatGrouper? _sheetFormatGrouper;
    private static PaperSizeManager? _paperSizeManager;
    private static DwgExportProcessor? _dwgProcessor;
    private static NwcExportProcessor? _nwcProcessor;
    private static PrinterPdfProcessor? _pdfProcessor;
    private static ExportCoordinator? _exportCoordinator;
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
            _directoryService = new DirectoryService(AppLoggerFactory.CreateLogger<DirectoryService>());
            _sheetExportService = new SheetExportService(AppLoggerFactory.CreateLogger<SheetExportService>());
            _printSettingsManager = new PrintSettingsManager(AppLoggerFactory.CreateLogger<PrintSettingsManager>());
            _sheetFormatGrouper = new SheetFormatGrouper(AppLoggerFactory.CreateLogger<SheetFormatGrouper>());
            _paperSizeManager = new PaperSizeManager(AppLoggerFactory.CreateLogger<PaperSizeManager>());

            // ── 2. Processors ──────────────────────────────────────
            _dwgProcessor = new DwgExportProcessor(
                AppLoggerFactory.CreateLogger<DwgExportProcessor>(),
                _sheetExportService,
                _directoryService);

            _nwcProcessor = new NwcExportProcessor(
                AppLoggerFactory.CreateLogger<NwcExportProcessor>(),
                _directoryService);

            _pdfProcessor = new PrinterPdfProcessor(
                AppLoggerFactory.CreateLogger<PrinterPdfProcessor>(),
                _directoryService,
                _sheetExportService,
                _printSettingsManager,
                _sheetFormatGrouper,
                _paperSizeManager);

            // ── 3. Coordinator ─────────────────────────────────────
            IExportProcessor[] processors = [_dwgProcessor, _nwcProcessor, _pdfProcessor];
            _exportCoordinator = new ExportCoordinator(processors, AppLoggerFactory.CreateLogger<ExportCoordinator>());

            // ── 4. Executor (only caller is WorkerBridge) ──────────
            _executor = CreateExecutor();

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
        if (type == typeof(WorkerCommandHandler))
        {
            return new WorkerCommandHandler(_executor!, AppLoggerFactory.CreateLogger<WorkerCommandHandler>());
        }

        throw new InvalidOperationException($"Unknown handler type: {type.Name}. Register it in {nameof(AppServices)}.{nameof(ResolveHandlerType)}.");
    }

    // ── Private helpers ────────────────────────────────────────────────

    private static void ConfigureLogging()
    {
        string documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string logDir = Path.Combine(documentsPath, "RevitBIMFusion");

        // Per-module file + catch-all (RevitBIMFusion.log). Each file is
        // reset on every host start — see BimLoggerOptions.
        string[] modules = ["ExportModule", "WorkerBridge"];
        BimLogManager.Configure(logDir, modules);

        // Match previous LoggingExtensions behaviour:
        // - DEBUG builds: min level = Debug (includes Debug, Info, Warn, Error, Fatal)
        // - RELEASE builds: min level = Information (skips Trace and Debug)
        bool isDebug = IsDebug();
        Microsoft.Extensions.Logging.LogLevel minLevel = isDebug
            ? Microsoft.Extensions.Logging.LogLevel.Debug
            : Microsoft.Extensions.Logging.LogLevel.Information;
        AppLoggerFactory.Initialize(writeToDebug: isDebug, minLevel: minLevel);

        HookUnhandledExceptions();
    }

    private static IBimTaskExecutor CreateExecutor() => new BimTaskExecutor(_exportCoordinator!, AppLoggerFactory.CreateLogger<BimTaskExecutor>());

    private static bool IsDebug()
    {
#if DEBUG
        return true;
#else
        return false;
#endif
    }

    private static void HookUnhandledExceptions() => AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs args)
    {
        try
        {
            IBimLegacyLogger logger = BimLogManager.GetLogger("UnhandledException");
            if (args.ExceptionObject is Exception ex)
            {
                logger.Fatal(ex, "Domain unhandled exception");
            }
            else
            {
                logger.Fatal("Domain unhandled exception: {0}", args.ExceptionObject);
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
