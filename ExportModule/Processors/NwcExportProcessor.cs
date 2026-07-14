using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using ExportModule.Core;
using ExportModule.Services;
using Microsoft.Extensions.Logging;

namespace ExportModule.Processors;

public sealed class NwcExportProcessor(ILogger<NwcExportProcessor> logger, NwcViewService viewService) : IExportProcessor
{
    public ExportType Type => ExportType.Nwc;
    private const string FileExtension = ".nwc";

    /// <summary>NWC не использует листы. Execute полностью переопределён.</summary>
    public ExportResult Execute(UIDocument uidoc, ExportRequest request)
    {
        logger.LogInformation("Starting NWC export for {FileName}", request.RevitFileName);

        _ = DirectoryLocator.EnsureCreated(request.ExportDirectory);

        (View3D? view, bool wasCreated) = viewService.PrepareForExport(uidoc.Document);

        if (view is null)
        {
            return ExportResult.Failure("Cannot create 3D view for NWC export.");
        }

        string outputPath = Path.Combine(request.ExportDirectory, $"{request.RevitFileName}{FileExtension}");

        var options = new NavisworksExportOptions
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

        // После void-экспорта файл проверяется с ограниченными повторами.
        bool succeeded = FileValidator.Verify(
            () => uidoc.Document.Export(exportDir, fileName, options),
            outputPath,
            logger);

        viewService.CleanupFailedExport(uidoc.Document, view, wasCreated && !succeeded);

        return succeeded
            ? ExportResult.Success(outputPath)
            : ExportResult.Failure($"NWC file was not created at {outputPath}.");
    }
}
