using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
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

        Document doc = uidoc.Document;
        return viewService.Export3D(uidoc, request, "VRPACK", "FBX", (view, folder, fileName) =>
        {
            var views = new ViewSet();
            views.Insert(view);
            doc.Export(folder, fileName, views, new FBXExportOptions());
        });
    }
}
