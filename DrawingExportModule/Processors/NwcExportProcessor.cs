using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingExportModule.Core;
using DrawingExportModule.Services;
using Microsoft.Extensions.Logging;

namespace DrawingExportModule.Processors;

public sealed class NwcExportProcessor(ILogger<NwcExportProcessor> logger, NwcViewService viewService) : IExportProcessor
{
    public ExportType Type => ExportType.Nwc;

    public ExportResult Execute(UIDocument uidoc, ExportRequest request)
    {
        logger.LogInformation("Starting NWC export for {FileName}", request.RevitFileName);

        Document doc = uidoc.Document;
        return viewService.Export3D(uidoc, request, "NWC", "NWC", (view, folder, fileName) =>
        {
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

            doc.Export(folder, fileName, options);
        });
    }
}
