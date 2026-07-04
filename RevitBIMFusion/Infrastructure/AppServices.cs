using CommonUtils.Commands;
using CommonUtils.Logging;
using ExportModule.Core;
using ExportModule.Infrastructure;
using ExportModule.Processors;
using ExportModule.Services;
using RevitBIMFusion.Infrastructure.Worker;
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

    // ── Инициализация ───────────────────────────────────────────────────

    /// <summary>
    /// Строит граф объектов и настраивает файловый логгер.
    /// Вызывается один раз из Application.OnStartup() на UI-потоке.
    /// </summary>
    public static void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        _ = LogManager.ResolveLogger();

        // ── 1. Базовые сервисы ─────────────────────────────────
        var sheetExportService = new SheetExportService(LoggerFactory.CreateLogger<SheetExportService>());
        var paperSizeManager = new PaperSizeManager(LoggerFactory.CreateLogger<PaperSizeManager>());

        // ── 2. Процессоры ──────────────────────────────────────
        var dwgProcessor = new DwgExportProcessor(
            LoggerFactory.CreateLogger<DwgExportProcessor>(),
            sheetExportService);

        var nwcViewService = new NwcViewService(LoggerFactory.CreateLogger<NwcViewService>());

        var nwcProcessor = new NwcExportProcessor(
            LoggerFactory.CreateLogger<NwcExportProcessor>(),
            nwcViewService);

        var dataExporter = new ElementDataExporter(LoggerFactory.CreateLogger<ElementDataExporter>());
        var dataProcessor = new DataExportProcessor(
            LoggerFactory.CreateLogger<DataExportProcessor>(),
            dataExporter);

        var pdfProcessor = new PrinterPdfProcessor(
            LoggerFactory.CreateLogger<PrinterPdfProcessor>(),
            sheetExportService,
            paperSizeManager);

        var ifcProcessor = new IfcExportProcessor(
            LoggerFactory.CreateLogger<IfcExportProcessor>());

        // ── 3. Координатор ─────────────────────────────────────
        IExportProcessor[] processors = [dwgProcessor, nwcProcessor, pdfProcessor, dataProcessor, ifcProcessor];
        var exportCoordinator = new ExportCoordinator(processors, LoggerFactory.CreateLogger<ExportCoordinator>());

        // ── 4. Исполнитель WorkerBridge ────────────────────────
        _executor = new TaskExecutor(exportCoordinator, LoggerFactory.CreateLogger<TaskExecutor>());

        // ── 5. Публикация готового резолвера ───────────────────
        HandlerRegistry.SetResolver(ResolveHandlerType);

        // _initialized остаётся false при исключении выше — повторный вызов Initialize() может восстановиться.
        _initialized = true;
    }

    // ── Поиск обработчиков ─────────────────────────────────────────────

    /// <summary>Резолвит хендлер по типу. Вызывается из HandlerRegistry.</summary>
    private static object ResolveHandlerType(Type type)
    {
        // ponytail: экспорт запускается только через WorkerBridge.
        return type == typeof(WorkerCommandHandler)
            ? (object)new WorkerCommandHandler(_executor!, LoggerFactory.CreateLogger<WorkerCommandHandler>())
            : throw new InvalidOperationException($"Unknown handler type: {type.Name}. Register it in {nameof(AppServices)}.{nameof(ResolveHandlerType)}.");
    }



}
