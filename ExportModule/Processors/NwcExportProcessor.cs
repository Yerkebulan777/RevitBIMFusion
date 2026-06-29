using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using ExportModule.Core;
using ExportModule.Services;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;

namespace ExportModule.Processors;

public sealed class NwcExportProcessor(ILogger<NwcExportProcessor> logger, NwcViewService viewService) : IExportProcessor
{
    public ExportType Type => ExportType.Nwc;
    private const string FileExtension = ".nwc";
    private const string FolderName = "05_NWC";

    /// <summary>NWC не использует листы. Execute полностью переопределён.</summary>
    public ExportResult Execute(UIDocument uidoc, ExportRequest request)
    {
        logger.LogInformation("Starting NWC export for {FileName}", request.RevitFileName);

        string exportDir = DirectoryLocator.EnsureCreated(Path.Combine(request.BaseExportDirectory, FolderName));

        (View3D? view, bool wasCreated) = viewService.PrepareForExport(uidoc.Document);

        if (view is null)
        {
            return ExportResult.Failure("Cannot create 3D view for NWC export.");
        }

        string outputPath = Path.Combine(exportDir, $"{request.RevitFileName}{FileExtension}");
        bool succeeded = RunNwcExport(uidoc.Document, view, outputPath);

        viewService.CleanupFailedExport(uidoc.Document, view, wasCreated && !succeeded);

        return succeeded
            ? ExportResult.Success(outputPath)
            : ExportResult.Failure($"NWC file was not created at {outputPath}.");
    }

    public bool CanExport(UIDocument uidoc)
    {
        if (uidoc?.Document == null)
        {
            logger.LogWarning("NWC export skipped: active document is not available");
            return false;
        }

        // GetElementCount() быстрее .Any() на больших моделях — не материализует предикат.
        using FilteredElementCollector collector = uidoc.Document.CollectElements();
        int elementCount = collector
            .WhereElementIsNotElementType()
            .GetElementCount();

        if (elementCount == 0)
        {
            logger.LogWarning("NWC export skipped: document contains no elements");
            return false;
        }

        return true;
    }

    private bool RunNwcExport(Document doc, View3D view, string outputPath)
    {
        NavisworksExportOptions options = new()
        {
            ExportScope = NavisworksExportScope.View,
            Coordinates = NavisworksCoordinates.Shared,
            ConvertElementProperties = true,
            ExportRoomAsAttribute = true,
            DivideFileIntoLevels = true,
            ExportRoomGeometry = false,
            ExportParts = false,
            ExportLinks = false,
            ExportUrls = false,
            ViewId = view.Id
        };

        string? exportDir = Path.GetDirectoryName(outputPath);
        string fileName = Path.GetFileNameWithoutExtension(outputPath);

        // doc.Export is void (no return value); FileValidator.Verify with Action
        // runs the export and checks File.Exists after (with bounded retry).
        return FileValidator.Verify(
            () => doc.Export(exportDir, fileName, options),
            outputPath,
            logger);
    }
}
