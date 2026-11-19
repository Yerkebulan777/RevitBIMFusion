using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using DrawingExportModule.Core;
using DrawingExportModule.Services;
using Microsoft.Extensions.Logging;

namespace DrawingExportModule.Processors;

/// <summary>Экспорт 3D-вида модели в FBX для VR-движков (Twinmotion, Unreal, Unity).</summary>
public sealed class VrpackExportProcessor(ILogger<VrpackExportProcessor> logger, NwcViewService viewService) : IExportProcessor
{
    public ExportType Type => ExportType.Vrpack;

    public ExportResult Execute(UIDocument uidoc, ExportRequest request)
    {
        logger.LogInformation("Starting VRPACK FBX export for {FileName}", request.RevitFileName);

        (View3D? view, bool wasCreated) = viewService.PrepareForExport(uidoc.Document);

        if (view is null)
        {
            return ExportResult.Failure("Cannot create 3D view for VRPACK export.");
        }

        string outputPath = request.OutputFilePath!;

        string? exportDir = Path.GetDirectoryName(outputPath);
        string fileName = Path.GetFileNameWithoutExtension(outputPath);

        var views = new ViewSet();
        views.Insert(view);

        uidoc.Document.Export(exportDir, fileName, views, new FBXExportOptions());
        bool succeeded = FileValidator.VerifyFileWithRetry(outputPath, logger);

        viewService.CleanupFailedExport(uidoc.Document, view, wasCreated && !succeeded);

        return succeeded
            ? ExportResult.Success(outputPath)
            : ExportResult.Failure($"FBX file was not created at {outputPath}.");
    }
}
