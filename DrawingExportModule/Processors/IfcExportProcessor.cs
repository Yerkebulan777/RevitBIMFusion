using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingExportModule.Core;
using DrawingExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DrawingExportModule.Processors;

public sealed class IfcExportProcessor(ILogger<IfcExportProcessor> logger, NwcViewService viewService) : IExportProcessor
{
    public ExportType Type => ExportType.Ifc;

    public ExportResult Execute(UIDocument uidoc, ExportRequest request)
    {
        logger.LogInformation("Starting IFC export for {FileName}", request.RevitFileName);

        Document doc = uidoc.Document;
        return viewService.Export3D(doc, request, "IFC", "IFC", logger, (view, folder, fileName) =>
        {
            var options = new IFCExportOptions
            {
                FileVersion = IFCVersion.IFC2x3,
                ExportBaseQuantities = false,
                WallAndColumnSplitting = false,
                FilterViewId = view.Id
            };

            options.AddOption("SitePlacement", "Shared"); // same coordinates as the NWC export
            viewService.HideElementsByName(doc, view);
            if (!TransactionHelper.CreateTransaction(doc, "IFC export", () => { _ = doc.Export(folder, fileName, options); }, logger))
            {
                throw new InvalidOperationException("IFC export transaction did not complete");
            }
        });
    }
}
