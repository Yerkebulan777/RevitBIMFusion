using CommonUtils.Commands;
using CommonUtils.Logging;
using ExportModule.Commands;
using ExportModule.Core;
using ExportModule.Infrastructure;
using ExportModule.Processors;
using ExportModule.Services;
using RevitBIMFusion.Infrastructure.Worker;
using System.IO;
using System.Text.Json;
using WorkerBridge.Commands;
using WorkerBridge.Core;

namespace RevitBIMFusion.Infrastructure;

/// <summary>
/// Static composition root — replaces the DI container with manual wiring.
/// Owns the lifetime of every singleton service and creates command handlers
/// on demand.
/// </summary>
/// <remarks>
/// Call <see cref="Initialize"/> once from <c>Application.OnStartup</c> after
/// <see cref="RevitUtils.Hosting.AssemblyResolver.Install"/>.
/// </remarks>
public static class AppServices
{
    // ── Singletons ──────────────────────────────────────────────────────
    private static DirectoryService? _directoryService;
    private static SheetExportService? _sheetExportService;
    private static PrintSettingsManager? _printSettingsManager;
    private static CustomPaperSizeManager? _customPaperSizeManager;
    private static DwgExportProcessor? _dwgProcessor;
    private static NwcExportProcessor? _nwcProcessor;
    private static PrinterPdfProcessor? _pdfProcessor;
    private static ExportCoordinator? _exportCoordinator;
    private static IBimTaskExecutor? _executor;
    private static readonly object _initLock = new();
    private static int _initialized;

    // ── Initialisation ──────────────────────────────────────────────────

    /// <summary>
    /// Builds the entire object graph and configures the in-house file logger.
    /// Thread-safe via double-checked locking: <see cref="_initialized"/>
    /// is published <b>after</b> all allocations succeed, so a failed init
    /// never poisons the process — a subsequent call will retry.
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

            try
            {
                // ── 1. Leaf services (depend only on loggers) ──────────
                _directoryService = new DirectoryService(AppLoggerFactory.CreateLogger<DirectoryService>());
                _sheetExportService = new SheetExportService(AppLoggerFactory.CreateLogger<SheetExportService>());
                _printSettingsManager = new PrintSettingsManager(AppLoggerFactory.CreateLogger<PrintSettingsManager>());
                _customPaperSizeManager = new CustomPaperSizeManager(AppLoggerFactory.CreateLogger<CustomPaperSizeManager>());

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
                    _customPaperSizeManager);

                // ── 3. Coordinator ─────────────────────────────────────
                IExportProcessor[] processors = [_dwgProcessor, _nwcProcessor, _pdfProcessor];
                _exportCoordinator = new ExportCoordinator(processors, AppLoggerFactory.CreateLogger<ExportCoordinator>());

                // ── 4. Executor first (no handler calls happen during init) ─
                _executor = CreateExecutor();

                // ── 5. Publish resolver LAST — only when everything is ready ─
                HandlerRegistry.SetResolver(ResolveHandlerType);

                // Publish success: all subsequent callers see initialized.
                Volatile.Write(ref _initialized, 1);
            }
            catch
            {
                // Leave _initialized at 0 so a retry (OnStartup rollback +
                // reload) can recover. Clear partial state to avoid leaks.
                ClearPartialState();
                throw;
            }
        }
    }

    // ── Handler resolution ─────────────────────────────────────────────

    /// <summary>
    /// Resolves a handler by type. Called via <see cref="HandlerRegistry"/>.
    /// </summary>
    private static object ResolveHandlerType(Type type)
    {
        if (type == typeof(PrinterPdfHandler))
        {
            return new PrinterPdfHandler(_exportCoordinator!, AppLoggerFactory.CreateLogger<PrinterPdfHandler>());
        }

        if (type == typeof(DwgHandler))
        {
            return new DwgHandler(_exportCoordinator!, AppLoggerFactory.CreateLogger<DwgHandler>());
        }

        if (type == typeof(NwcHandler))
        {
            return new NwcHandler(_exportCoordinator!, AppLoggerFactory.CreateLogger<NwcHandler>());
        }

        if (type == typeof(WorkerCommandHandler))
        {
            // Note: WorkerCommandHandler is the only one that depends on the executor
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

    private static IBimTaskExecutor CreateExecutor()
    {
        try
        {
            string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "appsettings.json");
            if (File.Exists(configPath))
            {
                string json = File.ReadAllText(configPath);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("WorkerBridge", out JsonElement bridgeSection) &&
                    bridgeSection.TryGetProperty("ExecutorType", out JsonElement executorType))
                {
                    string? type = executorType.GetString();
                    if (string.Equals(type, "MOCK", StringComparison.OrdinalIgnoreCase))
                    {
                        return new MockBimTaskExecutor(AppLoggerFactory.CreateLogger<MockBimTaskExecutor>());
                    }
                }
            }
        }
        catch
        {
            // Fallback to Production
        }

        return new BimTaskExecutor(_exportCoordinator!, AppLoggerFactory.CreateLogger<BimTaskExecutor>());
    }

    /// <summary>
    /// Resets all static fields so a retry after a failed init can start fresh.
    /// </summary>
    private static void ClearPartialState()
    {
        _directoryService = null;
        _sheetExportService = null;
        _printSettingsManager = null;
        _customPaperSizeManager = null;
        _dwgProcessor = null;
        _nwcProcessor = null;
        _pdfProcessor = null;
        _exportCoordinator = null;
        _executor = null;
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
        catch
        {
            // Intentionally swallowed — last line of defence.
        }

        try
        {
            BimLogManager.Shutdown();
        }
        catch
        {
            // Nothing more to do.
        }
    }
}
