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

    private const double SmallRunMaxMm = 50;

    private static readonly HashSet<ElementId> RunCategories = [.. new[]
    {
        BuiltInCategory.OST_PipeCurves,
        BuiltInCategory.OST_FlexPipeCurves,
        BuiltInCategory.OST_DuctCurves,
        BuiltInCategory.OST_FlexDuctCurves,
        BuiltInCategory.OST_Conduit,
        BuiltInCategory.OST_PipeFitting,
        BuiltInCategory.OST_PipeAccessory,
        BuiltInCategory.OST_DuctFitting,
        BuiltInCategory.OST_DuctAccessory,
        BuiltInCategory.OST_ConduitFitting,
        // Insulation is a separate element and would stay visible as an empty shell.
        BuiltInCategory.OST_PipeInsulations,
        BuiltInCategory.OST_DuctInsulations,
        BuiltInCategory.OST_DuctLinings
    }.Select(category => new ElementId(category))];

    private static readonly BuiltInParameter[] RunSizeParameters =
    [
        BuiltInParameter.RBS_PIPE_DIAMETER_PARAM,
        BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM,
        BuiltInParameter.RBS_CURVE_DIAMETER_PARAM,
        BuiltInParameter.RBS_CURVE_WIDTH_PARAM,
        BuiltInParameter.RBS_CURVE_HEIGHT_PARAM
    ];

    private static readonly ElementId MechanicalEquipmentId = new(BuiltInCategory.OST_MechanicalEquipment);

    internal ExportResult Export3D(
        Document doc, ExportRequest request, string exportName, string fileFormat,
        Action<View3D, string?, string> exportView)
    {
        (View3D? view, bool wasCreated) = PrepareForExport(doc);
        if (view is null)
        {
            return ExportResult.Failure($"Cannot create 3D view for {exportName} export.");
        }

        ExportResult result = ExportCleaned(doc, view, request, fileFormat, exportView);
        if (wasCreated && !result.IsSuccess)
        {
            DeleteView(doc, view);
        }

        return result;
    }

    private ExportResult ExportCleaned(Document doc, View3D serviceView, ExportRequest request, string fileFormat, Action<View3D, string?, string> exportView)
    {
        ImportCleanupHelper.DeleteImports(doc, Logger);
        if (ImportCleanupHelper.HasImportedDwgInstances(doc))
        {
            return ExportResult.Failure($"Imported DWG files could not be removed; {fileFormat} export cancelled.");
        }

        if (CreateExportCopy(doc, serviceView) is not { } exportCopy)
        {
            return ExportResult.Failure($"The 3D service view could not be copied; {fileFormat} export cancelled.");
        }

        try
        {
            // ClashWorks keeps them hidden too. Not required for the export: a colleague may own the shared view.
            _ = HideElements(doc, exportCopy, serviceView, IsServiceElement);

            if (!HideElements(doc, exportCopy, exportCopy, element => IsServiceElement(element) || IsSmallRun(element)))
            {
                return ExportResult.Failure($"Service elements and small pipes could not be hidden; {fileFormat} export cancelled.");
            }

            if (HasVisibleLinkedImport(doc, exportCopy))
            {
                return ExportResult.Failure($"Linked CAD files could not be hidden; {fileFormat} export cancelled.");
            }

            string outputPath = request.OutputFilePath!;
            bool succeeded = StagedExport.Run(outputPath, Logger, (folder, fileName) => exportView(exportCopy, folder, fileName));
            return succeeded
                ? ExportResult.Success(outputPath)
                : ExportResult.Failure($"{fileFormat} file was not created at {outputPath}.");
        }
        finally
        {
            DeleteView(doc, exportCopy);
        }
    }

    // Editing the shared view would lock it for colleagues until this user synchronizes.
    // The section box ClashWorks leaves goes off: a view collector skips what it cuts off, and no export may be cut by it.
    private View3D? CreateExportCopy(Document doc, View3D serviceView)
    {
        try
        {
            return TransactionHelper.CreateTransaction(doc, "Copy 3D view for export", () =>
            {
                View3D copy = serviceView.Duplicate(ViewDuplicateOption.Duplicate).ToElement<View3D>(doc);
                copy.IsSectionBoxActive = false;
                return copy;
            }, Logger);
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
        {
            Logger.LogWarning(ex, "Failed to copy 3D service view {ViewId}", serviceView.Id);
            return null;
        }
    }

    // Elements come from the export copy, which has no section box, and are hidden in the target view.
    private bool HideElements(Document doc, View3D exportCopy, View3D targetView, Func<Element, bool> shouldHide)
    {
        try
        {
            using FilteredElementCollector viewCollector = doc.CollectElements(exportCopy.Id);
            var elementsToHide = viewCollector
                .WhereElementIsNotElementType()
                .Where(e => shouldHide(e) && e.CanBeHidden(targetView) && !e.IsHidden(targetView))
                .Select(e => e.Id)
                .ToList();

            if (elementsToHide.Count == 0)
            {
                return true;
            }

            // Rolls back on an error: otherwise a view owned by a colleague could stop the export with a Revit dialog.
            if (!TransactionHelper.CreateTransaction(doc, "Hide elements for 3D export",
                () => targetView.HideElements(elementsToHide), Logger, rollbackOnError: true))
            {
                return false;
            }

            Logger.LogDebug("Hidden in 3D view {ViewId}: {Count}", targetView.Id, elementsToHide.Count);
            return true;
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
        {
            Logger.LogWarning(ex, "Failed to hide elements in 3D view {ViewId}", targetView.Id);
            return false;
        }
    }

    private static bool IsSmallRun(Element element) =>
        element.Category is { } category
        && RunCategories.Contains(category.Id)
        && HasSmallSize(element is InsulationLiningBase layer ? layer.HostElementId.ToElementOrDefault(element.Document) : element);

    // The larger side decides, for a fitting or accessory its largest connector; without a readable size the element stays visible.
    private static bool HasSmallSize(Element? element)
    {
        double size = element switch
        {
            MEPCurve run => RunSizeParameters.Max(parameter => run.FindParameter(parameter)?.AsDouble() ?? 0),
            FamilyInstance { MEPModel.ConnectorManager: { } manager } =>
                manager.Connectors.Cast<Connector>().Select(ConnectorSize).DefaultIfEmpty().Max(),
            _ => 0
        };
        return size > 0 && UnitManager.FootToMm(size) <= SmallRunMaxMm;
    }

    // Electrical connectors (a valve actuator) and logical ones have no size, and reading it throws.
    private static double ConnectorSize(Connector connector)
    {
        if (connector.Domain is not (Domain.DomainPiping or Domain.DomainHvac or Domain.DomainCableTrayConduit)
            || (connector.ConnectorType & ConnectorType.Physical) == 0)
        {
            return 0;
        }

        try
        {
            return connector.Shape switch
            {
                ConnectorProfileType.Round => connector.Radius * 2,
                ConnectorProfileType.Rectangular or ConnectorProfileType.Oval => Math.Max(connector.Width, connector.Height),
                _ => 0
            };
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            // The API documents Width and Height for rectangular connectors only: an unreadable oval one keeps
            // its element visible instead of cancelling the export.
            return double.PositiveInfinity;
        }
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

    private void DeleteView(Document doc, View3D view)
    {
        if (!view.IsValidObject)
        {
            return;
        }

        try
        {
            if (!TransactionHelper.CreateTransaction(doc, "Clean up 3D export view", () => { _ = doc.Delete(view.Id); }, logger: null))
            {
                throw new InvalidOperationException("Clean up 3D export view transaction did not complete");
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

            bool configured = TransactionHelper.CreateTransaction(doc, "Configure 3D view for export", () =>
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

    private static bool IsLinkedImport(Element element) => element is ImportInstance { IsLinked: true };

    private static bool HasServiceName(Element element) =>
        element.Name is string name
        && (name.Contains("#", StringComparison.Ordinal) || name.Contains("временные", StringComparison.OrdinalIgnoreCase));

    // Element.Name of a family instance is its type name.
    private static bool IsSupplyValve(Element element) =>
        element.Category?.Id.Equals(MechanicalEquipmentId) == true
        && element.Name.StartsWith("клапан_приточный", StringComparison.OrdinalIgnoreCase);

    // The collector returns only what the view shows; a linked import still in it after hiding would reach the export.
    private static bool HasVisibleLinkedImport(Document doc, View3D view)
    {
        using FilteredElementCollector viewCollector = doc.CollectElements(view.Id);
        return viewCollector.OfClass(typeof(ImportInstance)).Cast<ImportInstance>().Any(instance => instance.IsLinked);
    }

    // Linked DWG are hidden, not deleted, because the file link must survive.
    private static bool IsServiceElement(Element element) =>
        IsLinkedImport(element) || HasServiceName(element) || IsSupplyValve(element);
}
