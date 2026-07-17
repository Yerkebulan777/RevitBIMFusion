using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using ExportModule.Core;
using Microsoft.Extensions.Logging;

namespace ExportModule.Processors;

/// <summary>Экспорт модели в Industry Foundation Classes (IFC).</summary>
public sealed class IfcExportProcessor(ILogger<IfcExportProcessor> logger) : IExportProcessor
{
    public ExportType Type => ExportType.Ifc;
    private const string FileExtension = ".ifc";

    public ExportResult Execute(UIDocument uidoc, ExportRequest request)
    {
        logger.LogInformation("Starting IFC export for {FileName}", request.RevitFileName);

        _ = DirectoryLocator.EnsureCreated(request.ExportDirectory);
        string outputPath = Path.Combine(request.ExportDirectory, $"{request.RevitFileName}{FileExtension}");

        var options = new IFCExportOptions
        {
            // IFC2x3 — максимальная совместимость между R19–R26.
            // IFC4 доступен на R19+, но 2x3 — безопасный дефолт для всех версий.
            FileVersion = IFCVersion.IFC2x3,
            ExportBaseQuantities = false,
            WallAndColumnSplitting = false,
        };

        string? exportDir = Path.GetDirectoryName(outputPath);
        string fileName = Path.GetFileNameWithoutExtension(outputPath);

        // IFC-экспорт, в отличие от DWG/NWC/PDF, требует открытой транзакции:
        // иначе Document.Export бросает ModificationOutsideTransactionException.
        bool succeeded = FileValidator.Verify(
            () =>
            {
                using Transaction tx = new(uidoc.Document, "IFC export");
                _ = tx.Start();
                uidoc.Document.Export(exportDir, fileName, options);
                _ = tx.Commit();
            },
            outputPath,
            logger);

        return succeeded
            ? ExportResult.Success(outputPath)
            : ExportResult.Failure($"IFC file was not created at {outputPath}.");
    }
}
