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

            if (!TryGetSelection(uidoc, out FamilyInstance? selectedMass, out IList<Curve>? boundaryCurves, out string selectionMessage))
            {
                _logger.LogWarning("Invalid SiteLayout selection: {SelectionMessage}", selectionMessage);
                message = selectionMessage;
                return Result.Cancelled;
            }

            _window.ViewModel.LoadParameters(savedParams);

            SiteLayoutParameters parameters = _window.ViewModel.GetParameters();

            EnsureLandAreaGlobalParameter(doc);

            if (boundaryCurves is not null)
            {
                _logger.LogInformation("Selected {CurveCount} boundary lines", boundaryCurves.Count);

                Level baseLevel = GetBaseLevel(doc);

                _logger.LogInformation("Base level: {LevelName}", baseLevel.Name);

                FamilyInstance? massInstance = _massService.CreateSiteLayoutMass(doc, boundaryCurves, parameters, baseLevel, activeView);

                _logger.LogInformation("Mass created successfully. ID={MassId}", massInstance?.Id);
            }
            else
            {
                FamilyInstance massInstance = selectedMass!;

                _logger.LogInformation("Using existing mass instance. ID={MassId}", massInstance.Id);

                _massService.ApplySiteLayoutToExistingMass(doc, massInstance, parameters, activeView);

                _logger.LogInformation("SiteLayout applied to existing mass. ID={MassId}", massInstance.Id);
            }

            SettingsService.SaveParameters(parameters);

            return Result.Succeeded;
        }
        finally
        {
            PressShowMassButton(uiapp);
        }
    }

    private static void EnsureLandAreaGlobalParameter(Document doc)
    {
        double defaultAreaSqm = UnitManager.CubicFootToCubicMeter(0);
        const string landAreaParameterName = "РџР»РѕС‰Р°РґСЊ Р·РµРјРµР»СЊРЅРѕРіРѕ СѓС‡Р°СЃС‚РєР°";

        GlobalParameter globalParameter = GlobalParameterHelper.GetOrCreateGlobalParameter(doc, landAreaParameterName, SpecTypeId.Area, defaultAreaSqm);

        Console.WriteLine(globalParameter.Name);

        // TODO: Bind this global parameter to the target family parameter (details to be СѓС‚РѕС‡РЅРµРЅС‹).
    }

    private static void PressShowMassButton(UIApplication uiapp)
    {
        RevitCommandId commandId = RevitCommandId.LookupCommandId("ID_SHOW_MASS_STANDARD");

        if (uiapp.CanPostCommand(commandId))
        {
            uiapp.PostCommand(commandId);
        }
    }

    private static bool TryGetSelection(UIDocument uiDoc, out FamilyInstance? massInstance, out IList<Curve>? boundaryCurves, out string message)
    {
        massInstance = null;
        boundaryCurves = null;
        message = "Р’С‹Р±РµСЂРёС‚Рµ РѕРґРЅСѓ С„РѕСЂРјСѓ РёР»Рё Р·Р°РјРєРЅСѓС‚С‹Рµ Р»РёРЅРёРё РіСЂР°РЅРёС† Р·РґР°РЅРёСЏ.";

        ICollection<ElementId> selectedIds = uiDoc.Selection.GetElementIds();

        if (selectedIds.Count == 1 && TryGetSelectedMass(uiDoc, selectedIds.First(), out massInstance))
        {
            return true;
        }

        if (selectedIds.Count > 1 && TryGetSelectedBoundaryCurves(uiDoc, selectedIds, out boundaryCurves))
        {
            return true;
        }

        return false;
    }

    private static bool TryGetSelectedMass(UIDocument uiDoc, ElementId selectedId, out FamilyInstance? massInstance)
    {
        massInstance = null;

        Element? element = uiDoc.Document.GetElement(selectedId);

        return element is not null && TryGetMassInstance(element, out massInstance);
    }

    private static bool TryGetSelectedBoundaryCurves(UIDocument uiDoc, ICollection<ElementId> selectedIds, out IList<Curve>? curves)
    {
        curves = [];

        foreach (ElementId elementId in selectedIds)
        {
            Element? element = uiDoc.Document.GetElement(elementId);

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

            curves = null;
            return false;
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

