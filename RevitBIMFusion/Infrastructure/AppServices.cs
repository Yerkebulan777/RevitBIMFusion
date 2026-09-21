using CommonUtils.Commands;
using CommonUtils.Logging;
using DrawingExportModule.Core;
using DrawingExportModule.Infrastructure;
using DrawingExportModule.Processors;
using DrawingExportModule.Services;
using ProjectParametersExportModule.Services;
using RevitBIMFusion.Commands;
using WorkerBridge.Commands;
using WorkerBridge.Core;
using WorkerBridge.Services;

namespace RevitBIMFusion.Infrastructure;

/// <summary>
/// Создаёт синглтоны и резолвит хендлеры команд.
/// </summary>
public static class AppServices
{
    private static IWorkerCommand[]? _workerCommands;
    private static ExportCoordinator? _exportCoordinator;
    private static ProjectParameterFopExporter? _projectParameterFopExporter;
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

        var projectParameterFopExporter = new ProjectParameterFopExporter(LoggerFactory.CreateLogger<ProjectParameterFopExporter>());
        _projectParameterFopExporter = projectParameterFopExporter;

        // ── 2. Процессоры ──────────────────────────────────────

        var nwcProcessor = new NwcExportProcessor(LoggerFactory.CreateLogger<NwcExportProcessor>(), nwcViewService);

        var dataProcessor = new DataExportProcessor(LoggerFactory.CreateLogger<DataExportProcessor>(), dataExporter);

        var dwgProcessor = new DwgExportProcessor(LoggerFactory.CreateLogger<DwgExportProcessor>(), sheetExportService);

        var pdfProcessor = new PrinterPdfProcessor(LoggerFactory.CreateLogger<PrinterPdfProcessor>(), sheetExportService, paperSizeManager);

        // ── 3. Координатор ─────────────────────────────────────

        IExportProcessor[] processors = [dwgProcessor, nwcProcessor, pdfProcessor, dataProcessor, ifcProcessor];

        var exportCoordinator = new ExportCoordinator(processors, LoggerFactory.CreateLogger<ExportCoordinator>());
        _exportCoordinator = exportCoordinator;

        // ── 4. Команды WorkerBridge ────────────────────────────
        var taskExecutor = new TaskExecutor(exportCoordinator, LoggerFactory.CreateLogger<TaskExecutor>());

        var documentResaver = new DocumentResaver(LoggerFactory.CreateLogger<DocumentResaver>());

        _workerCommands =
        [
            new ExportWorkerCommand(ExportType.Pdf, taskExecutor, LoggerFactory.CreateLogger<ExportWorkerCommand>()),
            new ExportWorkerCommand(ExportType.Dwg, taskExecutor, LoggerFactory.CreateLogger<ExportWorkerCommand>()),
            new ExportWorkerCommand(ExportType.Nwc, taskExecutor, LoggerFactory.CreateLogger<ExportWorkerCommand>()),
            new ExportWorkerCommand(ExportType.Ifc, taskExecutor, LoggerFactory.CreateLogger<ExportWorkerCommand>()),
            new ExportWorkerCommand(ExportType.Data, taskExecutor, LoggerFactory.CreateLogger<ExportWorkerCommand>()),
            new ResaveWorkerCommand(documentResaver),
        ];

        // ── 5. Публикация готового резолвера ───────────────────
        HandlerRegistry.SetResolver(ResolveHandlerType);

        // _initialized остаётся false при исключении выше — повторный вызов Initialize() может восстановиться.
        _initialized = true;
    }

    // ── Поиск обработчиков ─────────────────────────────────────────────

    /// <summary>Резолвит хендлер по типу. Вызывается из HandlerRegistry.</summary>
    private static object ResolveHandlerType(Type type)
    {
        return type switch
        {
            _ when type == typeof(WorkerCommandHandler)
                => new WorkerCommandHandler(_workerCommands!, LoggerFactory.CreateLogger<WorkerCommandHandler>()),
            _ when type == typeof(AutoDimensionHandler)
                => new AutoDimensionHandler(),
            _ when type == typeof(AutoDimensionPerimeterHandler)
                => new AutoDimensionPerimeterHandler(),
            _ when type == typeof(AutoDimensionFinishHandler)
                => new AutoDimensionFinishHandler(),
            _ when type == typeof(AutoDimensionOffsetHandler)
                => new AutoDimensionOffsetHandler(),
            _ when type == typeof(AutoDimensionMergeHandler)
                => new AutoDimensionMergeHandler(),
            _ when type == typeof(ProjectParametersExportHandler)
                => new ProjectParametersExportHandler(_projectParameterFopExporter!, LoggerFactory.CreateLogger<ProjectParametersExportHandler>()),
            _ when type == typeof(ExportPdfHandler)
                => new ExportPdfHandler(_exportCoordinator!, LoggerFactory.CreateLogger<ExportPdfHandler>()),
            _ when type == typeof(ExportDwgHandler)
                => new ExportDwgHandler(_exportCoordinator!, LoggerFactory.CreateLogger<ExportDwgHandler>()),
            _ when type == typeof(ExportNwcHandler)
                => new ExportNwcHandler(_exportCoordinator!, LoggerFactory.CreateLogger<ExportNwcHandler>()),
            _ when type == typeof(ExportIfcHandler)
                => new ExportIfcHandler(_exportCoordinator!, LoggerFactory.CreateLogger<ExportIfcHandler>()),
            _ when type == typeof(ExportDataHandler)
                => new ExportDataHandler(_exportCoordinator!, LoggerFactory.CreateLogger<ExportDataHandler>()),
            _ => throw new InvalidOperationException($"Unknown handler type: {type}"),
        };
    }
}
