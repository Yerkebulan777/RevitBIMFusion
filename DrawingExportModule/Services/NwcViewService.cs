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
        // Resolved first: with no view and none created, the export stops with the model unchanged.
        View3D? template = ViewHelper.FindNavisworksViewTemplate(doc);
        View3D? view = ViewHelper.FindNavisworksView(doc) ?? CreateViewFromTemplate(doc, template);
        if (view is null)
        {
            // A perspective view that keeps the name (say, a colleague owns it) blocks the new view and is not in the list below.
            string blocker = ViewHelper.Find3DView(doc, NavisworksViewSelector.PreferredViewName) is { IsPerspective: true }
                ? $"'{NavisworksViewSelector.PreferredViewName}' is a perspective view; rename it. "
                : string.Empty;
            return ExportResult.Failure(
                "No 3D view with 'Navisworks' in its name (perspective views do not count) and none could be created "
                + $"from a 3D view template with 'Navisworks' in its name (see the log); {exportName} export cancelled. "
                + $"{blocker}3D views that can be renamed: {Describe3DViews(doc)}.");
        }

        Logger.LogInformation("3D export source view {ViewId}: {ViewName}", view.Id, view.Name);
        if (template is not null && !AssignViewTemplate(doc, view, template))
        {
            return ExportResult.Failure(
                $"View template '{template.Name}'could not be assigned to 3D view '{view.Name}' (see the log); {exportName} export cancelled.");
        }

        // Outdated next to the Navisworks view; ClashWorks copies that view again when it next needs one.
        // Kept while it is active or owned by a colleague: the export does not read it.
        if (ViewHelper.Find3DView(doc, NavisworksViewSelector.ServiceViewName) is { } outdated)
        {
            DeleteView(doc, outdated);
        }

        return ExportCleaned(doc, view, request, fileFormat, exportView);
    }

    // Kept in the model for the next export and ClashWorks; a worker run does not save it and creates it again.
    private View3D? CreateViewFromTemplate(Document doc, View3D? template)
    {
        if (template is null)
        {
            return null;
        }

        try
        {
            string? perspectiveName = null;
            View3D created = TransactionHelper.CreateTransaction(doc, "Create Navisworks view", () =>
            {
                perspectiveName = FreePreferredName(doc);
                View3D view = ViewHelper.CreateIsometric3DView(doc, NavisworksViewSelector.PreferredViewName);
                view.ViewTemplateId = template.Id;
                return view;
            }, Logger, rollbackOnError: true);
            if (perspectiveName is not null)
            {
                Logger.LogWarning("Perspective view {ViewName} renamed to {NewName}", NavisworksViewSelector.PreferredViewName, perspectiveName);
            }

            Logger.LogInformation("3D view {ViewName} created from template {TemplateName}", created.Name, template.Name);
            return created;
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
        {
            Logger.LogWarning(ex, "Failed to create a 3D view from template {TemplateName}", template.Name);
            return null;
        }
    }

    // A perspective view is never exported, so it gives the preferred name up to the new view. Returns its new name.
    private static string? FreePreferredName(Document doc)
    {
        if (ViewHelper.Find3DView(doc, NavisworksViewSelector.PreferredViewName) is not { IsPerspective: true } perspective)
        {
            return null;
        }

        string name = $"{NavisworksViewSelector.PreferredViewName}_персп";
        if (ViewHelper.Find3DView(doc, name) is not null)
        {
            name = $"{name}_{ElementIdHelper.GetRaw(perspective.Id)}";
        }

        perspective.Name = name;
        return name;
    }

    // Every Navisworks view gets the template. False when one cannot take it (a colleague owns it): nothing is exported.
    private bool AssignViewTemplate(Document doc, View3D view, View3D template)
    {
        if (view.ViewTemplateId == template.Id)
        {
            return true;
        }

        try
        {
            if (TransactionHelper.CreateTransaction(doc, "Assign Navisworks view template",
                () => { view.ViewTemplateId = template.Id; }, Logger, rollbackOnError: true))
            {
                Logger.LogInformation("Template {TemplateName} assigned to 3D view {ViewName}", template.Name, view.Name);
                return true;
            }

            Logger.LogWarning("Template {TemplateName} not assigned to 3D view {ViewName}", template.Name, view.Name);
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
        {
            Logger.LogWarning(ex, "Template {TemplateName} not assigned to 3D view {ViewName}", template.Name, view.Name);
        }

        return false;
    }

    // Only views worth renaming: no perspective, no ClashWorks view, no personal "{3D - user}" view Revit makes per colleague.
    private static string Describe3DViews(Document doc)
    {
        string names = string.Join(", ", ViewHelper.Get3DViews(doc)
            .Where(view => !view.IsPerspective && view.Name != NavisworksViewSelector.ServiceViewName
                && !NavisworksViewSelector.IsPersonalView(view.Name))
            .OrderBy(view => view.Name, StringComparer.OrdinalIgnoreCase)
            .Select(view => $"'{view.Name}'"));
        return names.Length == 0 ? "none" : names;
    }

    private ExportResult ExportCleaned(Document doc, View3D sourceView, ExportRequest request, string fileFormat, Action<View3D, string?, string> exportView)
    {
        ImportCleanupHelper.DeleteImports(doc, Logger);
        if (ImportCleanupHelper.HasImportedDwgInstances(doc))
        {
            return ExportResult.Failure($"Imported DWG files could not be removed; {fileFormat} export cancelled.");
        }

        if (CreateExportCopy(doc, sourceView) is not { } exportCopy)
        {
            return ExportResult.Failure($"The 3D view could not be copied; {fileFormat} export cancelled.");
        }

        try
        {
            if (!HideElements(doc, exportCopy, element => IsServiceElement(element) || IsSmallRun(element)))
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

    // Export settings go on a copy: apart from the assigned template the user's view stays as set up.
    // Nothing of the user's view may cut the export: a view collector skips what a box or temporary isolation hides.
    private View3D? CreateExportCopy(Document doc, View3D sourceView)
    {
        try
        {
            return TransactionHelper.CreateTransaction(doc, "Copy 3D view for export", () =>
            {
                View3D copy = sourceView.Duplicate(ViewDuplicateOption.Duplicate).ToElement<View3D>(doc);
                // A view template would lock the settings below.
                copy.ViewTemplateId = ElementId.InvalidElementId;
                copy.IsSectionBoxActive = false;
                copy.CropBoxActive = false;
                if (copy.IsTemporaryHideIsolateActive())
                {
                    copy.DisableTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate);
                }

                copy.DetailLevel = ViewDetailLevel.Fine;
                copy.DisplayStyle = DisplayStyle.ShadingWithEdges;
                foreach (BuiltInCategory category in CategoriesToHide)
                {
                    ElementId categoryId = new(category);
                    if (copy.CanCategoryBeHidden(categoryId))
                    {
                        copy.SetCategoryHidden(categoryId, true);
                    }
                }

                return copy;
            }, Logger);
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
        {
            Logger.LogWarning(ex, "Failed to copy 3D view {ViewId}", sourceView.Id);
            return null;
        }
    }

    // The export copy has no section box or crop, so its collector returns the elements they cut off too.
    private bool HideElements(Document doc, View3D view, Func<Element, bool> shouldHide)
    {
        try
        {
            using FilteredElementCollector viewCollector = doc.CollectElements(view.Id);
            var elementsToHide = viewCollector
                .WhereElementIsNotElementType()
                .Where(e => shouldHide(e) && e.CanBeHidden(view) && !e.IsHidden(view))
                .Select(e => e.Id)
                .ToList();

            if (elementsToHide.Count == 0)
            {
                return true;
            }

            // Rolls back on an error instead of stopping the export with a Revit dialog.
            if (!TransactionHelper.CreateTransaction(doc, "Hide elements for 3D export",
                () => view.HideElements(elementsToHide), Logger, rollbackOnError: true))
            {
                return false;
            }

            Logger.LogDebug("Hidden in 3D view {ViewId}: {Count}", view.Id, elementsToHide.Count);
            return true;
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
        {
            Logger.LogWarning(ex, "Failed to hide elements in 3D view {ViewId}", view.Id);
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

    // A view that stays is not an export failure: the active view and a colleague's view cannot be deleted.
    private void DeleteView(Document doc, View3D view)
    {
        if (!view.IsValidObject)
        {
            return;
        }

        ElementId viewId = view.Id;
        string viewName = view.Name;
        try
        {
            if (TransactionHelper.CreateTransaction(doc, "Clean up 3D export view", () => { _ = doc.Delete(viewId); }, logger: null, rollbackOnError: true))
            {
                Logger.LogInformation("3D view deleted: {ViewName} ({ViewId})", viewName, viewId);
                return;
            }

            Logger.LogWarning("3D view not deleted: {ViewName} ({ViewId})", viewName, viewId);
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
        {
            Logger.LogWarning(ex, "3D view not deleted: {ViewName} ({ViewId})", viewName, viewId);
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
        return viewCollector.OfClass(typeof(ImportInstance)).Any(IsLinkedImport);
    }

    // Linked DWG are hidden, not deleted, because the file link must survive.
    private static bool IsServiceElement(Element element) =>
        IsLinkedImport(element) || HasServiceName(element) || IsSupplyValve(element);
}
