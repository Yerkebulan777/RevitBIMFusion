using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using SiteLayout.Models;
using SiteLayout.Services;
using SiteLayout.Views;

namespace SiteLayout.Commands;

public sealed class SiteLayoutHandler(ILogger<SiteLayoutHandler> logger, MassCreationService massService, SiteLayoutParametersWindow window) : ICommandHandler
{
    private readonly MassCreationService _massService = massService ?? throw new ArgumentNullException(nameof(massService));
    private readonly ILogger<SiteLayoutHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    private readonly SiteLayoutParametersWindow _window = window ?? throw new ArgumentNullException(nameof(window));

    public Result Execute(CommandContext context, out string message)
    {
        UIDocument uidoc = CommandContext.UiApplication.ActiveUIDocument;
        UIApplication uiapp = CommandContext.UiApplication;
        View? activeView = uidoc.ActiveView;
        Document? doc = uidoc.Document;
        message = string.Empty;

        ArgumentNullException.ThrowIfNull(doc, nameof(doc));
        ArgumentNullException.ThrowIfNull(uiapp, nameof(uiapp));
        ArgumentNullException.ThrowIfNull(activeView, nameof(activeView));

        SiteLayoutParameters savedParams = SettingsService.LoadLastParameters();
        SiteLayoutParameters parameters = savedParams;

        try
        {
            if (!TryGetSelectionContext(uidoc, out SelectionContext selectionContext, out string selectionMessage))
            {
                _logger.LogWarning("Invalid SiteLayout selection: {SelectionMessage}", selectionMessage);
                message = selectionMessage;
                return Result.Cancelled;
            }

            _window.ViewModel.LoadParameters(savedParams);

            parameters = _window.ViewModel.GetParameters();

            EnsureLandAreaGlobalParameter(doc);

            if (selectionContext.Mode == SelectionMode.BoundaryLines)
            {
                IList<Curve> curves = selectionContext.Curves;

                _logger.LogInformation("Selected {CurveCount} boundary lines", curves.Count);

                Level baseLevel = GetBaseLevel(doc);

                _logger.LogInformation("Base level: {LevelName}", baseLevel.Name);

                FamilyInstance? massInstance = MassCreationService.CreateSiteLayoutMass(doc, curves, parameters, baseLevel, activeView);

                _logger.LogInformation("Mass created successfully. ID={MassId}", massInstance?.Id);
            }
            else
            {
                FamilyInstance massInstance = selectionContext.MassInstance!;

                _logger.LogInformation("Using existing mass instance. ID={MassId}", massInstance.Id);

                MassCreationService.ApplySiteLayoutToExistingMass(doc, massInstance, parameters, activeView);

                _logger.LogInformation("SiteLayout applied to existing mass. ID={MassId}", massInstance.Id);
            }

            return Result.Succeeded;
        }
        finally
        {
            SettingsService.SaveParameters(parameters);
            PressShowMassButton(uiapp);
        }
    }

    private static void EnsureLandAreaGlobalParameter(Document doc)
    {
        double defaultAreaSqm = UnitManager.CubicFootToCubicMeter(0);
        const string landAreaParameterName = "Площадь земельного участка";

        GlobalParameter globalParameter = GlobalParameterHelper.GetOrCreateGlobalParameter(doc, landAreaParameterName, SpecTypeId.Area, defaultAreaSqm);

        Console.WriteLine(globalParameter.Name);

        // TODO: Bind this global parameter to the target family parameter (details to be уточнены).
    }

    private static void PressShowMassButton(UIApplication uiapp)
    {
        RevitCommandId commandId = RevitCommandId.LookupCommandId("ID_SHOW_MASS_STANDARD");

        if (uiapp.CanPostCommand(commandId))
        {
            uiapp.PostCommand(commandId);
        }
    }

    private static bool TryGetSelectionContext(UIDocument uiDoc, out SelectionContext selectionContext, out string message)
    {
        selectionContext = default!;
        message = string.Empty;

        ICollection<ElementId> selectedIds = uiDoc.Selection.GetElementIds();

        if (selectedIds.Count == 0)
        {
            message = "Не выбраны элементы. Выберите линии границы Mass или форму массы.";
            return false;
        }

        IList<Curve>? curves = SelectBoundaryLines(uiDoc, selectedIds);

        if (curves is { Count: > 0 })
        {
            selectionContext = new SelectionContext(SelectionMode.BoundaryLines, curves, null);
            return true;
        }

        if (selectedIds.Count == 1)
        {
            Element? element = uiDoc.Document.GetElement(selectedIds.First());

            if (element is not null && TryGetMassInstance(element, out FamilyInstance? massInstance))
            {
                selectionContext = new SelectionContext(SelectionMode.MassForm, [], massInstance);
                return true;
            }
        }

        message = "Выберите только линии границы Mass или одну форму массы.";
        return false;
    }

    private static IList<Curve>? SelectBoundaryLines(UIDocument uiDoc, ICollection<ElementId> selectedIds)
    {
        List<Curve> curves = [];

        foreach (ElementId elementId in selectedIds)
        {
            Element? element = uiDoc.Document.GetElement(elementId);

            if (element is null)
            {
                return null;
            }

            if (element is CurveElement curveElement)
            {
                curves.Add(curveElement.GeometryCurve);
                continue;
            }

            if (element is ModelCurve modelCurve)
            {
                curves.Add(modelCurve.GeometryCurve);
                continue;
            }

            return null;
        }

        return curves;
    }

    private static Level GetBaseLevel(Document doc)
    {
        return new FilteredElementCollector(doc)
            .OfClass(typeof(Level)).Cast<Level>()
            .OrderBy(l => l.Elevation)
            .FirstOrDefault()!;
    }

    private static bool TryGetMassInstance(Element element, out FamilyInstance? massInstance)
    {
        massInstance = element as FamilyInstance;

        if (massInstance is null)
        {
            return false;
        }

        Category? category = massInstance.Category;

        if (category is null)
        {
            return false;
        }

        ElementId categoryId = category.Id;

        return categoryId == new ElementId(BuiltInCategory.OST_Mass)
            || categoryId == new ElementId(BuiltInCategory.OST_MassForm);
    }

    private enum SelectionMode
    {
        BoundaryLines,
        MassForm
    }

    private sealed record SelectionContext(SelectionMode Mode, IList<Curve> Curves, FamilyInstance? MassInstance);
}
