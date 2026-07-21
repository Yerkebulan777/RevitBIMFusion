using CommonUtils.Commands;
using CommonUtils.Logging;
using DimensionModule.Core;
using ExportModule.Core;
using ExportModule.Infrastructure;
using ExportModule.Processors;
using ExportModule.Services;
using RevitBIMFusion.Commands;
using RevitBIMFusion.Infrastructure.Worker;
using WorkerBridge.Commands;
using WorkerBridge.Core;
using WorkerBridge.Services;

namespace RevitBIMFusion.Infrastructure;

/// <summary>
/// Создаёт синглтоны и резолвит хендлеры команд.
/// </summary>
public static class AppServices
{
    private static IBimTaskExecutor? _executor;
    private static PlanDimensionCoordinator? _dimensionCoordinator;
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

        _dimensionCoordinator = new PlanDimensionCoordinator(LoggerFactory.CreateLogger<PlanDimensionCoordinator>());

        // ── 4. Исполнитель WorkerBridge ────────────────────────
        _executor = new TaskExecutor(exportCoordinator, _dimensionCoordinator!, LoggerFactory.CreateLogger<TaskExecutor>());

        // ── 5. Публикация готового резолвера ───────────────────
        HandlerRegistry.SetResolver(ResolveHandlerType);

        // _initialized остаётся false при исключении выше — повторный вызов Initialize() может восстановиться.
        _initialized = true;
    }

    // ── Поиск обработчиков ─────────────────────────────────────────────

    /// <summary>Резолвит хендлер по типу. Вызывается из HandlerRegistry.</summary>
    private static object ResolveHandlerType(Type type)
    {
        if (type == typeof(WorkerCommandHandler))
        {
            return new WorkerCommandHandler(_executor!, LoggerFactory.CreateLogger<WorkerCommandHandler>());
        }

        if (type == typeof(AutoDimensionCommandHandler))
        {
            return new AutoDimensionCommandHandler(_dimensionCoordinator!, LoggerFactory.CreateLogger<AutoDimensionCommandHandler>());
        }

        return ResolveTestHandler(type);
    }


    /// <summary>Резолвит тестовые хендлеры экспорта; каждый оборачивает боевой WorkerCommandHandler.</summary>
    private static object ResolveTestHandler(Type type)
    {
        WorkerCommandHandler worker = new(_executor!, LoggerFactory.CreateLogger<WorkerCommandHandler>());

        return type switch
        {
            _ when type == typeof(TestExportCommandHandler<PdfMarker>) =>
                new TestExportCommandHandler<PdfMarker>(worker, LoggerFactory.CreateLogger<TestExportCommandHandler<PdfMarker>>()),
            _ when type == typeof(TestExportCommandHandler<DwgMarker>) =>
                new TestExportCommandHandler<DwgMarker>(worker, LoggerFactory.CreateLogger<TestExportCommandHandler<DwgMarker>>()),
            _ when type == typeof(TestExportCommandHandler<NwcMarker>) =>
                new TestExportCommandHandler<NwcMarker>(worker, LoggerFactory.CreateLogger<TestExportCommandHandler<NwcMarker>>()),
            _ when type == typeof(TestExportCommandHandler<IfcMarker>) =>
                new TestExportCommandHandler<IfcMarker>(worker, LoggerFactory.CreateLogger<TestExportCommandHandler<IfcMarker>>()),
            _ when type == typeof(TestExportCommandHandler<DataMarker>) =>
                new TestExportCommandHandler<DataMarker>(worker, LoggerFactory.CreateLogger<TestExportCommandHandler<DataMarker>>()),
            _ => throw new InvalidOperationException($"Unknown handler type: {type}")
        };
    }



}
