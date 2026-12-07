using CommonUtils.Logging;
using DrawingExportModule.Core;
using DrawingExportModule.Infrastructure;
using DrawingExportModule.Processors;
using DrawingExportModule.Services;
using RevitBIMFusion.Commands;
using WorkerBridge.Commands;
using WorkerBridge.Core;
using WorkerBridge.Services;

namespace RevitBIMFusion.Infrastructure;

public static class AppServices
{
    private static IWorkerCommand[]? _workerCommands;
    private static bool _initialized;

    internal static ExportCoordinator Exports { get; private set; } = null!;


    public static void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        _ = LogManager.ResolveLogger();
        PrintSettingsManager.RestoreAbandonedVirtualPrinters();


        var nwcViewService = new NwcViewService(LoggerFactory.CreateLogger<NwcViewService>());

        var ifcProcessor = new IfcExportProcessor(LoggerFactory.CreateLogger<IfcExportProcessor>());

        var paperSizeManager = new PaperSizeManager(LoggerFactory.CreateLogger<PaperSizeManager>());

        var sheetExportService = new SheetExportService(LoggerFactory.CreateLogger<SheetExportService>());


        var nwcProcessor = new NwcExportProcessor(LoggerFactory.CreateLogger<NwcExportProcessor>(), nwcViewService);

        var dataProcessor = new DataExportProcessor(LoggerFactory.CreateLogger<DataExportProcessor>());

        var vrpackProcessor = new VrpackExportProcessor(LoggerFactory.CreateLogger<VrpackExportProcessor>(), nwcViewService);

        var dwgProcessor = new DwgExportProcessor(LoggerFactory.CreateLogger<DwgExportProcessor>(), sheetExportService);

        var pdfProcessor = new PrinterPdfProcessor(LoggerFactory.CreateLogger<PrinterPdfProcessor>(), sheetExportService, paperSizeManager);


        IExportProcessor[] processors = [dwgProcessor, nwcProcessor, pdfProcessor, dataProcessor, ifcProcessor, vrpackProcessor];

        Exports = new ExportCoordinator(processors, LoggerFactory.CreateLogger<ExportCoordinator>());

        var taskExecutor = new TaskExecutor(Exports, LoggerFactory.CreateLogger<TaskExecutor>());

        var documentResaver = new DocumentResaver(LoggerFactory.CreateLogger<DocumentResaver>());

        _workerCommands =
        [
            new ExportWorkerCommand(ExportType.Pdf, taskExecutor, LoggerFactory.CreateLogger<ExportWorkerCommand>()),
            new ExportWorkerCommand(ExportType.Dwg, taskExecutor, LoggerFactory.CreateLogger<ExportWorkerCommand>()),
            new ExportWorkerCommand(ExportType.Nwc, taskExecutor, LoggerFactory.CreateLogger<ExportWorkerCommand>()),
            new ExportWorkerCommand(ExportType.Ifc, taskExecutor, LoggerFactory.CreateLogger<ExportWorkerCommand>()),
            new ExportWorkerCommand(ExportType.Data, taskExecutor, LoggerFactory.CreateLogger<ExportWorkerCommand>()),
            new ExportWorkerCommand(ExportType.Vrpack, taskExecutor, LoggerFactory.CreateLogger<ExportWorkerCommand>()),
            new ResaveWorkerCommand(documentResaver),
            new AutoDimensionWorkerCommand(LoggerFactory.CreateLogger<AutoDimensionWorkerCommand>()),
            new FamilyAutoValidateWorkerCommand(LoggerFactory.CreateLogger<FamilyAutoValidateWorkerCommand>()),
        ];

        _initialized = true;
    }

    internal static WorkerCommandHandler CreateWorkerHandler() =>
        new(_workerCommands!, LoggerFactory.CreateLogger<WorkerCommandHandler>());
}
