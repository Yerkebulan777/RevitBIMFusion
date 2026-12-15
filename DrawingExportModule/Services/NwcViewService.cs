using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
using DrawingExportModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DrawingExportModule.Services;

public sealed class NwcViewService(ILogger Logger)
{

    private static readonly BuiltInCategory[] CategoriesToHide =
    [
        BuiltInCategory.OST_MassForm,
        BuiltInCategory.OST_Lines
    ];

    internal ExportResult Export3D(
        Document doc, ExportRequest request, string exportName, string fileFormat, ILogger logger,
        Action<View3D, string?, string> exportView)
    {
        (View3D? view, bool wasCreated) = PrepareForExport(doc);
        if (view is null)
        {
            return ExportResult.Failure($"Cannot create 3D view for {exportName} export.");
        }

        string outputPath = request.OutputFilePath!;
        View3D serviceView = view;
        bool succeeded = StagedExport.Run(outputPath, logger, (folder, fileName) =>
        {
            // ClashWorks leaves its section box on the shared view; no 3D export may be cut by it.
            bool restoreSectionBox = serviceView.IsSectionBoxActive;
            if (restoreSectionBox)
            {
                SetServiceViewSectionBox(doc, serviceView, false);
            }

            try
            {
                exportView(serviceView, folder, fileName);
            }
            finally
            {
                if (restoreSectionBox)
                {
                    SetServiceViewSectionBox(doc, serviceView, true);
                }
            }
        });
        CleanupFailedExport(doc, view, wasCreated && !succeeded);
        return succeeded
            ? ExportResult.Success(outputPath)
            : ExportResult.Failure($"{fileFormat} file was not created at {outputPath}.");
    }

    public (View3D? View, bool WasCreated) PrepareForExport(Document doc)
    {
        (View3D? view, bool wasCreated) = FindOrCreateView(doc);

        if (view is not null)
        {
            ConfigureView(doc, view);
        }

        return (view, wasCreated);
    }

    public void Export(Document doc, View3D view, string? folder, string fileName, NavisworksExportOptions options)
    {
        HideElementsByName(doc, view);
        doc.Export(folder, fileName, options);
    }

    public void CleanupFailedExport(Document doc, View3D view, bool wasCreated)
    {
        if (!wasCreated || !view.IsValidObject)
        {
            return;
        }

        try
        {
            if (!TransactionHelper.CreateTransaction(doc, "Clean up NWC export view", () => { _ = doc.Delete(view.Id); }, logger: null))
            {
                throw new InvalidOperationException("Clean up NWC export view transaction did not complete");
            }
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
        {
            Logger.LogError(ex, "3D view cleanup failed");
        }
    }

    private (View3D? view, bool wasCreated) FindOrCreateView(Document doc)
    {
        // Looked up first so that an existing view costs no transaction.
        if (ViewHelper.Find3DView(doc, NavisworksViewSelector.ServiceViewName) is { } existing)
        {
            Logger.LogDebug("3D view reused: {ViewId}", existing.Id);
            return (existing, false);
        }

        try
        {
            (View3D created, string? origin) = TransactionHelper.CreateTransaction(
                doc, "Create 3D export view", () => ViewHelper.GetOrCreateNavisworksView(doc), logger: null);
            Logger.LogInformation("3D export view {ViewId}: {Origin}", created.Id, origin);
            return (created, origin is not null);
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
        {
            Logger.LogWarning(ex, "3D view create failed");
            return (null, false);
        }
    }

    private void ConfigureView(Document doc, View3D view)
    {
        try
        {
            bool changeDetailLevel = view.DetailLevel != ViewDetailLevel.Fine;
            bool changeDisplayStyle = view.DisplayStyle != DisplayStyle.ShadingWithEdges;
            ElementId[] categoriesToHide = CategoriesToHide
                .Select(category => new ElementId(category))
                .Where(id => view.CanCategoryBeHidden(id) && !view.GetCategoryHidden(id))
                .ToArray();

            if (!changeDetailLevel && !changeDisplayStyle && categoriesToHide.Length == 0)
            {
                return;
            }

            bool configured = TransactionHelper.CreateTransaction(doc, "Configure 3D view for NWC export", () =>
            {
                if (changeDetailLevel)
                {
                    view.DetailLevel = ViewDetailLevel.Fine;
                }

                if (changeDisplayStyle)
                {
                    view.DisplayStyle = DisplayStyle.ShadingWithEdges;
                }

                foreach (ElementId categoryId in categoriesToHide)
                {
                    view.SetCategoryHidden(categoryId, true);
                }
            }, logger: null);

            if (!configured)
            {
                throw new InvalidOperationException("Configure 3D view transaction did not complete");
            }

            Logger.LogDebug("3D view configured: {ViewId}", view.Id);
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
        {
            Logger.LogWarning(ex, "3D view config failed: {ViewId}", view.Id);
        }
    }

    private void SetServiceViewSectionBox(Document doc, View3D view, bool active)
    {
        if (!TransactionHelper.CreateTransaction(doc, "Set section box on the NWC service view", () =>
            {
                view.IsSectionBoxActive = active;
            }, Logger))
        {
            throw new InvalidOperationException($"Cannot set section box on the NWC service view to {active}.");
        }
    }

    private void HideElementsByName(Document doc, View3D view)
    {
        try
        {
            using FilteredElementCollector viewCollector = doc.CollectElements(view.Id);
            var elementsToHide = viewCollector
                .WhereElementIsNotElementType()
                .Where(e => e.Name is string name
                    && (name.Contains("#", StringComparison.Ordinal) || name.Contains("временные", StringComparison.OrdinalIgnoreCase))
                    && e.CanBeHidden(view) && !e.IsHidden(view))
                .Select(e => e.Id)
                .ToList();

            if (elementsToHide.Count == 0)
            {
                return;
            }

            if (TransactionHelper.CreateTransaction(doc, "Hide elements by name for NWC export",
                () => view.HideElements(elementsToHide), Logger))
            {
                Logger.LogDebug("Hidden by name in NWC export view {ViewId}: {Count}", view.Id, elementsToHide.Count);
            }
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
        {
            Logger.LogWarning(ex, "Failed to hide elements by name in NWC export view {ViewId}", view.Id);
        }
    }
}
