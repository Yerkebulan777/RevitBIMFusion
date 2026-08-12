using CommonUtils.Commands;
using CommonUtils.Logging;
using ExportModule.Core;
using ExportModule.Infrastructure;
using ExportModule.Processors;
using ExportModule.Services;
using RevitBIMFusion.Commands;
using VerticalReinforcementModule.Core;
using WorkerBridge.Commands;
using WorkerBridge.Services;

namespace RevitBIMFusion.Infrastructure;

/// <summary>
/// Создаёт синглтоны и резолвит хендлеры команд.
/// </summary>
public static class AppServices
{
    private static TaskExecutor? _executor;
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

        // ── 1. Cервисы ─────────────────────────────────

        var nwcViewService = new NwcViewService(LoggerFactory.CreateLogger<NwcViewService>());

        var ifcProcessor = new IfcExportProcessor(LoggerFactory.CreateLogger<IfcExportProcessor>());

        var dataExporter = new ElementDataExporter(LoggerFactory.CreateLogger<ElementDataExporter>());

        var paperSizeManager = new PaperSizeManager(LoggerFactory.CreateLogger<PaperSizeManager>());

        var sheetExportService = new SheetExportService(LoggerFactory.CreateLogger<SheetExportService>());

        // ── 2. Процессоры ──────────────────────────────────────

        var nwcProcessor = new NwcExportProcessor(LoggerFactory.CreateLogger<NwcExportProcessor>(), nwcViewService);

        var dataProcessor = new DataExportProcessor(LoggerFactory.CreateLogger<DataExportProcessor>(), dataExporter);

        var dwgProcessor = new DwgExportProcessor(LoggerFactory.CreateLogger<DwgExportProcessor>(), sheetExportService);

        var pdfProcessor = new PrinterPdfProcessor(LoggerFactory.CreateLogger<PrinterPdfProcessor>(), sheetExportService, paperSizeManager);

        // ── 3. Координатор ─────────────────────────────────────

        IExportProcessor[] processors = [dwgProcessor, nwcProcessor, pdfProcessor, dataProcessor, ifcProcessor];

        var exportCoordinator = new ExportCoordinator(processors, LoggerFactory.CreateLogger<ExportCoordinator>());

        // ── 4. Исполнитель WorkerBridge ────────────────────────
        _executor = new TaskExecutor(exportCoordinator, LoggerFactory.CreateLogger<TaskExecutor>());

        // ── 5. Обязательная инициализация нового модуля ──────
        _ = new VerticalReinforcementCoordinator(LoggerFactory.CreateLogger<VerticalReinforcementCoordinator>());

        // ── 6. Публикация готового резолвера ───────────────────
        HandlerRegistry.SetResolver(ResolveHandlerType);

        // _initialized остаётся false при исключении выше — повторный вызов Initialize() может восстановиться.
        _initialized = true;
    }

    // ── Поиск обработчиков ─────────────────────────────────────────────

    /// <summary>Резолвит хендлер по типу. Вызывается из HandlerRegistry.</summary>
    private static object ResolveHandlerType(Type type)
    {
        return type == typeof(WorkerCommandHandler)
            ? new WorkerCommandHandler(_executor!, LoggerFactory.CreateLogger<WorkerCommandHandler>())
            : type == typeof(AutoDimensiondHandler)
            ? (object)new AutoDimensiondHandler(LoggerFactory.CreateLogger<AutoDimensiondHandler>())
            : throw new InvalidOperationException($"Unknown handler type: {type}");
    }
}
