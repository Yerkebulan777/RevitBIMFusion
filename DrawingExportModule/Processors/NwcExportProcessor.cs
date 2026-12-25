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
            using var options = new NavisworksExportOptions
            {
                ExportScope = NavisworksExportScope.View,
                Coordinates = NavisworksCoordinates.Shared,
                ConvertElementProperties = true,
                Parameters = NavisworksParameters.All,
                ExportRoomAsAttribute = true,
                DivideFileIntoLevels = true,
                ExportRoomGeometry = false,
                ExportParts = false,
                ExportLinks = false,
                ExportUrls = false,
                ViewId = view.Id
            };

            ExportWithSource(doc, request.SourceRvtPath, () => doc.Export(folder, fileName, options));
        });
    }

    internal static void ExportWithSource(Document doc, string sourcePath, Action export)
    {
        var parameters = doc.ProjectInformation.GetParameters("SourceRvtPath");
        Parameter? existing = parameters.Count switch
        {
            0 => null,
            1 => parameters[0],
            _ => throw new InvalidOperationException("Multiple SourceRvtPath parameters on Project Information.")
        };
        if (existing is { StorageType: StorageType.String } && existing.AsString() == sourcePath)
        {
            export();
            return;
        }

        using var group = new TransactionGroup(doc, "Temporary NWC metadata");
        group.Start();
        try
        {
            using var transaction = new Transaction(doc, "Set SourceRvtPath");
            transaction.Start();
            Parameter parameter = existing ?? BindSourcePath(doc);
            if (parameter.StorageType != StorageType.String || parameter.IsReadOnly)
            {
                throw new InvalidOperationException("SourceRvtPath must be a writable text parameter.");
            }

            parameter.Set(sourcePath);
            if (transaction.Commit() != TransactionStatus.Committed || parameter.AsString() != sourcePath)
            {
                throw new InvalidOperationException("Could not set SourceRvtPath.");
            }

            export();
        }
        finally
        {
            if (group.RollBack() != TransactionStatus.RolledBack)
            {
                throw new InvalidOperationException("Could not roll back temporary NWC metadata.");
            }
        }
    }

    private static Parameter BindSourcePath(Document doc)
    {
        var app = doc.Application;
        string previous = app.SharedParametersFilename;
        string temporary = Path.GetTempFileName();
        try
        {
            app.SharedParametersFilename = temporary;
            var definitions = app.OpenSharedParameterFile().Groups.Create("NWC").Definitions;
#if REVIT2019
            using var options = new ExternalDefinitionCreationOptions("SourceRvtPath", ParameterType.Text);
#else
            using var options = new ExternalDefinitionCreationOptions("SourceRvtPath", SpecTypeId.String.Text);
#endif
            options.GUID = new Guid("25c2d767-7551-42fa-8a5f-4e53e8391ab0");
            Definition definition = definitions.Create(options);
            CategorySet categories = app.Create.NewCategorySet();
            categories.Insert(doc.Settings.Categories.get_Item(BuiltInCategory.OST_ProjectInformation));
            var binding = app.Create.NewInstanceBinding(categories);
#if REVIT2019
            bool bound = doc.ParameterBindings.Insert(definition, binding, BuiltInParameterGroup.PG_DATA);
#else
            bool bound = doc.ParameterBindings.Insert(definition, binding, GroupTypeId.Data);
#endif
            if (!bound)
            {
                throw new InvalidOperationException("Could not bind SourceRvtPath to Project Information.");
            }

            doc.Regenerate();
            return doc.ProjectInformation.get_Parameter(options.GUID)
                ?? throw new InvalidOperationException("SourceRvtPath is unavailable after binding.");
        }
        finally
        {
            try
            {
                app.SharedParametersFilename = previous;
            }
            finally
            {
                File.Delete(temporary);
            }
        }
    }
}
