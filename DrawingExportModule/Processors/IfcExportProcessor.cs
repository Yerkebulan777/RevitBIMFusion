using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using DrawingExportModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DrawingExportModule.Processors;

public sealed class IfcExportProcessor(ILogger<IfcExportProcessor> logger) : IExportProcessor
{
    public ExportType Type => ExportType.Ifc;

    public ExportResult Execute(UIDocument uidoc, ExportRequest request)
    {
        logger.LogInformation("Starting IFC export for {FileName}", request.RevitFileName);

        string outputPath = request.OutputFilePath!;

        var options = new IFCExportOptions
        {
            FileVersion = IFCVersion.IFC2x3,
            ExportBaseQuantities = false,
            WallAndColumnSplitting = false,
        };

        string? exportDir = Path.GetDirectoryName(outputPath);
        string fileName = Path.GetFileNameWithoutExtension(outputPath);

        if (!TransactionHelper.CreateTransaction(uidoc.Document, "IFC export", () => { _ = uidoc.Document.Export(exportDir, fileName, options); }, logger))
        {
            throw new InvalidOperationException("IFC export transaction did not complete");
        }

        bool succeeded = FileValidator.VerifyFileWithRetry(outputPath, logger);

        return succeeded
            ? ExportResult.Success(outputPath)
            : ExportResult.Failure($"IFC file was not created at {outputPath}.");
    }
}
