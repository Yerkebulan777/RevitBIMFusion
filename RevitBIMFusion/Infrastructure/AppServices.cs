using CommonUtils.Commands;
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
    private static ExportCoordinator? _exportCoordinator;
    private static bool _initialized;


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

        var exportCoordinator = new ExportCoordinator(processors, LoggerFactory.CreateLogger<ExportCoordinator>());
        _exportCoordinator = exportCoordinator;

        var taskExecutor = new TaskExecutor(exportCoordinator, LoggerFactory.CreateLogger<TaskExecutor>());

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

        HandlerRegistry.SetResolver(ResolveHandlerType);

        _initialized = true;
    }


    private static object ResolveHandlerType(Type type)
    {
        return type switch
        {
            _ when type == typeof(WorkerCommandHandler)
                => new WorkerCommandHandler(_workerCommands!, LoggerFactory.CreateLogger<WorkerCommandHandler>()),
            _ when type == typeof(AutoDimensionHandler)
                => new AutoDimensionHandler(),
            _ when type == typeof(AutoDimensionSettingsHandler)
                => new AutoDimensionSettingsHandler(),
            _ when type == typeof(AutoDimensionCopyHandler)
                => new AutoDimensionCopyHandler(),
            _ when type == typeof(FamilyAutoValidateHandler)
                => new FamilyAutoValidateHandler(),
            _ when type == typeof(FamilyAutoValidateFolderHandler)
                => new FamilyAutoValidateFolderHandler(),
            _ when type == typeof(FamilyAutoValidateSettingsHandler)
                => new FamilyAutoValidateSettingsHandler(),
            _ when type == typeof(ElementInfoHandler)
                => new ElementInfoHandler(),
            _ when type == typeof(ClashReviewHandler)
                => new ClashReviewHandler(),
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
