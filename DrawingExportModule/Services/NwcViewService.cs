using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using DrawingExportModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DrawingExportModule.Services;

public sealed class NwcViewService(ILogger Logger)
{

    // Hidden element by element: a view template can lock category visibility, but not this.
    private static readonly HashSet<ElementId> CategoriesToHide = [.. new[]
    {
        BuiltInCategory.OST_Mass,
        BuiltInCategory.OST_MassForm,
        BuiltInCategory.OST_Lines
    }.Select(category => category.ToElementId())];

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
    }.Select(category => category.ToElementId())];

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
        UIDocument uidoc, ExportRequest request, string exportName, string fileFormat,
        Action<View3D, string?, string> exportView)
    {
        Document doc = uidoc.Document;
        // Opened before the group: a view created inside it must not be active when it is rolled back.
        View3D? existing = ViewHelper.FindNavisworksView(doc);
        if (existing is not null)
        {
            ShowView(uidoc, existing);
        }

        // Everything the export changes or deletes is rolled back: a manual run leaves the model as it was.
        using var group = new TransactionGroup(doc, "Temporary 3D export preparation");
        if (group.Start() != TransactionStatus.Started)
        {
            return ExportResult.Failure($"Could not start the 3D export preparation; {exportName} export cancelled.");
        }

        try
        {
            return PrepareAndExport(doc, existing, request, exportName, fileFormat, exportView);
        }
        finally
        {
            if (group.RollBack() != TransactionStatus.RolledBack)
            {
                throw new InvalidOperationException("Could not roll back the 3D export preparation.");
            }
        }
    }

    private ExportResult PrepareAndExport(
        Document doc, View3D? existing, ExportRequest request, string exportName, string fileFormat,
        Action<View3D, string?, string> exportView)
    {
        View3D? template = ViewHelper.FindNavisworksViewTemplate(doc);
        View3D? view = existing ?? CreateNavisworksView(doc, template);
        if (view is null)
        {
            // A perspective view that keeps the name (say, a colleague owns it) blocks the new view and is not in the list below.
            string blocker = FindPerspectiveHolder(doc) is not null
                ? $"'{NavisworksViewSelector.PreferredViewName}' is a perspective view; rename it. "
                : string.Empty;
            return ExportResult.Failure(
                "No 3D view with 'Navisworks' in its name (perspective views do not count) and "
                + $"'{NavisworksViewSelector.PreferredViewName}' could not be created (see the log); {exportName} export cancelled. "
                + $"{blocker}3D views that can be renamed: {Describe3DViews(doc)}.");
        }

        if (template is not null && !AssignViewTemplate(doc, view, template))
        {
            return ExportResult.Failure(
                $"View template '{template.Name}' could not be assigned to 3D view '{view.Name}' (see the log); {exportName} export cancelled.");
        }

        if (!ConfigureView(doc, view))
        {
            return ExportResult.Failure(
                $"3D view '{view.Name}' could not be set up (see the log); {exportName} export cancelled.");
        }

        return ExportCleaned(doc, view, request, fileFormat, exportView);
    }

    private View3D? CreateNavisworksView(Document doc, View3D? template)
    {
        string? perspectiveName = null;
        View3D? created = TryChange(doc, "Create Navisworks view", NavisworksViewSelector.PreferredViewName, () =>
        {
            perspectiveName = FreePreferredName(doc);
            View3D view = ViewHelper.CreateIsometric3DView(doc, NavisworksViewSelector.PreferredViewName);
            // With no Navisworks template the view gets none, not even the view type's default.
            view.ViewTemplateId = template?.Id ?? ElementId.InvalidElementId;

            return view;
        });
        if (created is null)
        {
            return null;
        }

        if (perspectiveName is not null)
        {
            Logger.LogWarning("Perspective view {ViewName} renamed to {NewName}", NavisworksViewSelector.PreferredViewName, perspectiveName);
        }

        Logger.LogInformation("3D view {ViewName} created, view template: {TemplateName}", created.Name, template?.Name ?? "none");
        return created;
    }

    private static View3D? FindPerspectiveHolder(Document doc) =>
        ViewHelper.Find3DView(doc, NavisworksViewSelector.PreferredViewName) is { IsPerspective: true } view ? view : null;

    // A perspective view is never exported, so it gives the preferred name up to the new view. Returns its new name.
    private static string? FreePreferredName(Document doc)
    {
        if (FindPerspectiveHolder(doc) is not { } perspective)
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

        if (TryChange(doc, "Assign Navisworks view template", view.Name, () => view.ViewTemplateId = template.Id) is null)
        {
            return false;
        }

        Logger.LogInformation("Template {TemplateName} assigned to 3D view {ViewName}", template.Name, view.Name);
        return true;
    }

    // Nothing may cut the export: a view collector skips what a box or temporary isolation hides.
    // A view template keeps the detail level and style it controls.
    private bool ConfigureView(Document doc, View3D view)
    {
        View3D? configured = TryChange(doc, "Set up view for 3D export", view.Name, () => ApplyExportSettings(view));
        if (configured is null)
        {
            return false;
        }

        if (view.DetailLevel != ViewDetailLevel.Fine)
        {
            Logger.LogWarning("3D view {ViewName} exports at {DetailLevel} detail: its view template controls it", view.Name, view.DetailLevel);
        }

        return true;
    }

    // Returns the view so TryChange can tell success from failure.
    private static View3D ApplyExportSettings(View3D view)
    {
        view.IsSectionBoxActive = false;
        view.CropBoxActive = false;
        if (view.IsTemporaryHideIsolateActive())
        {
            view.DisableTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate);
        }

        // In this mode the collector may return hidden elements too.
        if (view.IsInTemporaryViewMode(TemporaryViewMode.RevealHiddenElements))
        {
            view.DisableTemporaryViewMode(TemporaryViewMode.RevealHiddenElements);
        }

        if (view.CanModifyDetailLevel())
        {
            view.DetailLevel = ViewDetailLevel.Fine;
        }

        if (view.CanModifyDisplayStyle())
        {
            view.DisplayStyle = DisplayStyle.ShadingWithEdges;
        }

        return view;
    }

    // Opened as ClashWorks opens its review view. A failure here does not stop the export.
    private void ShowView(UIDocument uidoc, View3D view)
    {
        if (ViewHelper.ActivateAndRefresh(uidoc, view, Logger))
        {
            ViewHelper.ZoomToFit(uidoc, view.Id);
        }
    }

    // Only views worth renaming: no perspective, no ClashWorks view, no personal "{3D - user}" view Revit makes per colleague.
    private static string Describe3DViews(Document doc)
    {
        IEnumerable<View3D> renamable = ViewHelper.Get3DViews(doc)
            .Where(view => !view.IsPerspective && view.Name != NavisworksViewSelector.ServiceViewName
                && !NavisworksViewSelector.IsPersonalView(view.Name));
        IEnumerable<string> names = renamable
            .OrderBy(view => view.Name, StringComparer.OrdinalIgnoreCase)
            .Select(view => $"'{view.Name}'");
        return JoinOrNone(names);
    }

    private static string JoinOrNone(IEnumerable<string> items)
    {
        string joined = string.Join(", ", items);
        return joined.Length == 0 ? "none" : joined;
    }

    private ExportResult ExportCleaned(Document doc, View3D view, ExportRequest request, string fileFormat, Action<View3D, string?, string> exportView)
    {
        ImportCleanupHelper.DeleteImports(doc, Logger);
        if (ImportCleanupHelper.HasImportedDwgInstances(doc))
        {
            return ExportResult.Failure($"Imported DWG files could not be removed; {fileFormat} export cancelled.");
        }

        if (!HideElements(doc, view))
        {
            return ExportResult.Failure($"Elements could not be hidden in 3D view '{view.Name}'; {fileFormat} export cancelled.");
        }

        LogSupplyValves(doc, view);

        if (HasVisibleLinkedImport(doc, view))
        {
            return ExportResult.Failure($"Linked CAD files could not be hidden; {fileFormat} export cancelled.");
        }

        string outputPath = request.OutputFilePath!;
        bool succeeded = StagedExport.Run(outputPath, Logger, (folder, fileName) => exportView(view, folder, fileName));
        return succeeded
            ? ExportResult.Success(outputPath)
            : ExportResult.Failure($"{fileFormat} file was not created at {outputPath}.");
    }

    // The view's collector skips elements already hidden by hand, so the log counts only those hidden here.
    private bool HideElements(Document doc, View3D view)
    {
        ILookup<bool, (Element Element, string? Reason)>? matches =
            TryChange(doc, "Hide elements for 3D export", view.Name, () => HideMatches(doc, view));
        if (matches is null)
        {
            return false;
        }

        string templateName = view.ViewTemplateId.ToElementOrDefault(doc)?.Name ?? "none";
        IEnumerable<string?> hiddenReasons = matches[true].Select(match => match.Reason);
        string hidden = CountByLabel(hiddenReasons);
        Logger.LogInformation(
            "3D view {ViewName} ({ViewId}): template {TemplateName}, detail {DetailLevel}, style {DisplayStyle}; hidden: {Hidden}",
            view.Name, view.Id, templateName, view.DetailLevel, view.DisplayStyle, hidden);
        if (matches[false].Any())
        {
            IEnumerable<string?> stuckReasons = matches[false].Select(match => match.Reason);
            string stuck = CountByLabel(stuckReasons);
            Logger.LogWarning("Left visible, Revit cannot hide them in 3D view {ViewName}: {Elements}", view.Name, stuck);
        }

        return true;
    }

    // Keyed by whether Revit can hide the match; those it can are hidden here.
    private static ILookup<bool, (Element Element, string? Reason)> HideMatches(Document doc, View3D view)
    {
        using FilteredElementCollector viewCollector = doc.CollectElements(view.Id);
        IEnumerable<Element> instances = viewCollector.WhereElementIsNotElementType();
        ILookup<bool, (Element Element, string? Reason)> found = instances
            .Select(element => (Element: element, Reason: HideReason(element)))
            .Where(match => match.Reason is not null && !match.Element.IsHidden(view))
            .ToLookup(match => match.Element.CanBeHidden(view));
        List<ElementId> ids = found[true].Select(match => match.Element.Id).ToList();
        if (ids.Count > 0)
        {
            view.HideElements(ids);
        }

        return found;
    }

    // Every element carrying the supply valve key, in any category: only Mechanical Equipment is hidden by it.
    private void LogSupplyValves(Document doc, View3D view)
    {
        using FilteredElementCollector instances = doc.CollectElements().OfClass(typeof(FamilyInstance));
        List<(Element Element, bool Hidden)> valves = instances
            .Where(HasSupplyValveName)
            .Select(valve => (Element: valve, Hidden: valve.IsHidden(view)))
            .ToList();
        IEnumerable<string> states = valves.Select(valve => $"{valve.Element.Category?.Name} {(valve.Hidden ? "hidden" : "not hidden")}");
        IEnumerable<string> shownIds = valves.Where(valve => !valve.Hidden).Select(valve => valve.Element.Id.ToString());
        string summary = CountByLabel(states);
        string notHidden = JoinOrNone(shownIds);
        Logger.LogInformation("Supply valves for 3D view {ViewName}: {Valves}; not hidden ids: {Ids}", view.Name, summary, notHidden);
    }

    private static string CountByLabel(IEnumerable<string?> labels)
    {
        IEnumerable<string> counts = labels.GroupBy(label => label).Select(group => $"{group.Key} {group.Count()}");
        return JoinOrNone(counts);
    }

    // Insulation takes the size of its host.
    private static bool IsSmallRun(Element element) =>
        HasSmallSize(element is InsulationLiningBase layer ? layer.HostElementId.ToElementOrDefault(element.Document) : element);

    // The larger side decides, for a fitting or accessory its largest connector; without a readable size the element stays visible.
    private static bool HasSmallSize(Element? element)
    {
        bool hasSize = false;
        bool ExceedsLimit(double size)
        {
            if (size <= 0)
            {
                return false;
            }
            hasSize = true;
            return UnitManager.FootToMm(size) > SmallRunMaxMm;
        }

        if (element is MEPCurve run)
        {
            foreach (BuiltInParameter parameter in RunSizeParameters)
            {
                if (ExceedsLimit(run.FindParameter(parameter)?.AsDouble() ?? 0))
                {
                    return false;
                }
            }
        }
        else if (element is FamilyInstance { MEPModel.ConnectorManager: { } manager })
        {
            foreach (Connector connector in manager.Connectors)
            {
                if (ExceedsLimit(ConnectorSize(connector)))
                {
                    return false;
                }
            }
        }

        return hasSize;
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

    // One transaction that rolls back on an error instead of showing a Revit dialog.
    // Null, logged once, when it did not go through, e.g. a colleague owns the view.
    private T? TryChange<T>(Document doc, string transactionName, string viewName, Func<T> change)
        where T : class
    {
        try
        {
            return TransactionHelper.CreateTransaction(doc, transactionName, change, logger: null, rollbackOnError: true);
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
        {
            Logger.LogWarning(ex, "'{Transaction}' failed for 3D view {ViewName}", transactionName, viewName);
            return null;
        }
    }

    private static bool IsLinkedImport(Element element) => element is ImportInstance { IsLinked: true };

    private static bool HasServiceName(Element element) =>
        element.Name is string name
        && (name.Contains("#", StringComparison.Ordinal) || name.Contains("временные", StringComparison.OrdinalIgnoreCase));

    // Element.Name of a family instance is its type name; the key may be in the family name instead.
    private static bool HasSupplyValveName(Element element) =>
        ContainsSupplyValveKey(element.Name) || ContainsSupplyValveKey((element as FamilyInstance)?.Symbol.FamilyName);

    private static bool ContainsSupplyValveKey(string? name) =>
        name?.Contains("клапан_приточный", StringComparison.OrdinalIgnoreCase) == true;

    // The collector returns only what the view shows; a linked import still in it after hiding would reach the export.
    private static bool HasVisibleLinkedImport(Document doc, View3D view)
    {
        using FilteredElementCollector viewCollector = doc.CollectElements(view.Id);
        return viewCollector.OfClass(typeof(ImportInstance)).Any(IsLinkedImport);
    }

    // Why the element stays out of the 3D export; null keeps it. Linked DWG are hidden, not deleted: the link must survive.
    private static string? HideReason(Element element) =>
        IsLinkedImport(element) ? "linked CAD"
        : HasServiceName(element) ? "service name"
        // Read once: each access to Category goes to Revit.
        : element.Category?.Id is not { } categoryId ? null
        : categoryId.Equals(MechanicalEquipmentId) && HasSupplyValveName(element) ? "supply valve"
        : CategoriesToHide.Contains(categoryId) ? "mass or line"
        : RunCategories.Contains(categoryId) && IsSmallRun(element) ? "small run"
        : null;
}
