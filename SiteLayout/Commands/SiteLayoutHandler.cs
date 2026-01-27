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

        try
        {
            SiteLayoutParameters savedParams = SettingsService.LoadLastParameters();

            if (TryGetSelection(uidoc, out FamilyInstance? selectedMass, out IList<Curve>? boundaryCurves, out string selectionMessage))
            {
                _window.ViewModel.LoadParameters(savedParams);

                EnsureLandAreaGlobalParameter(doc);

                if (boundaryCurves is not null)
                {
                    Level baseLevel = GetBaseLevel(doc);

                    _logger.LogInformation("Base level: {LevelName}", baseLevel.Name);

                    FamilyInstance? massInstance = _massService.CreateSiteLayoutMass(doc, boundaryCurves, savedParams, baseLevel, activeView);

                    _logger.LogInformation("Mass created successfully. ID={MassId}", massInstance?.Id);
                }

                if (selectedMass is not null)
                {
                    FamilyInstance massInstance = selectedMass!;

                    _massService.ApplySiteLayoutToExistingMass(doc, massInstance, savedParams, activeView);

                    _logger.LogInformation("Applied to existing mass. ID={MassId}", massInstance.Id);
                }

                SettingsService.SaveParameters(_window.ViewModel.GetParameters());

                return Result.Succeeded;
            }

            _logger.LogWarning("Invalid SiteLayout selection: {SelectionMessage}", selectionMessage);
            message = selectionMessage;
            return Result.Cancelled;
        }
        finally
        {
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

    private bool TryGetSelection(UIDocument uiDoc, out FamilyInstance? mass, out IList<Curve>? сurves, out string message)
    {
        mass = null;
        сurves = null;
        message = "Выберите одну форму или замкнутые линии границ здания.";

        ICollection<ElementId> selectedIds = uiDoc.Selection.GetElementIds();

        switch (selectedIds.Count)
        {
            case 1 when TryGetSelectedMass(uiDoc, selectedIds, out mass):
                _logger.LogInformation("Selected mass instance: {MassId}", mass!.Id);
                message = string.Empty;
                return true;
            case >= 3 when TryGetSelectedCurves(uiDoc, selectedIds, out сurves):
                _logger.LogInformation("Selected {CurveCount} curves.", сurves!.Count);
                message = string.Empty;
                return true;
            default:
                return false;
        }
    }

    private static bool TryGetSelectedMass(UIDocument uiDoc, ICollection<ElementId> selectedIds, out FamilyInstance? massInstance)
    {
        massInstance = null;

        Element? element = uiDoc.Document.GetElement(selectedIds.FirstOrDefault());

        return element is not null && TryGetMassInstance(element, out massInstance);
    }

    private static bool TryGetSelectedCurves(UIDocument uiDoc, ICollection<ElementId> selectedIds, out IList<Curve>? curves)
    {
        curves = [];

        foreach (ElementId elementId in selectedIds.Cast<ElementId>())
        {
            Element? element = uiDoc.Document.GetElement(elementId);

            if (element is CurveElement curveElement)
            {
                curves.Add(curveElement.GeometryCurve);
            }

            if (element is ModelCurve modelCurve)
            {
                curves.Add(modelCurve.GeometryCurve);
            }
        }

        return curves.Count > 0;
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
}

