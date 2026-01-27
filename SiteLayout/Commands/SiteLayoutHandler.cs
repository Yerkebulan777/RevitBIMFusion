using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Toolkit;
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
            Context.SuppressFailures();

            EnsureLandAreaGlobalParameter(doc);

            SiteLayoutParameters savedParams = SettingsService.LoadLastParameters();

            if (TryGetSelection(uidoc, out FamilyInstance? selectedMass, out IList<Curve>? сurves, out message))
            {
                _window.ViewModel.LoadParameters(savedParams);

                Level baseLevel = GetBaseLevel(doc);

                if (selectedMass is FamilyInstance existingMass)
                {
                    SiteLayoutParameters parameters = _window.ViewModel.GetParameters();

                    _massService.ApplySiteLayoutToExistingMass(doc, existingMass, parameters, activeView);

                    _logger.LogInformation("Applied to existing createdMass. ID={MassId}", existingMass?.Id);

                    SettingsService.SaveParameters(parameters);
                }

                if (сurves is not null)
                {
                    SiteLayoutParameters parameters = _window.ViewModel.GetParameters();

                    FamilyInstance? createdMass = _massService.CreateMass(doc, сurves, parameters, baseLevel, activeView);

                    _logger.LogInformation("Mass created successfully. ID={MassId}", createdMass?.Id);

                    SettingsService.SaveParameters(parameters);
                }

                return Result.Succeeded;
            }

            _logger.LogWarning("Invalid selection: {SelectionMessage}", message);
            return Result.Cancelled;
        }
        finally
        {
            Context.RestoreFailures();
            PressShowMassButton(uiapp);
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
                _logger.LogInformation("Selected createdMass existingMass: {MassId}", mass!.Id);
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

        return curves.Count > 3;
    }

    private static bool TryGetMassInstance(Element element, out FamilyInstance? massInstance)
    {
        if (element is FamilyInstance familyInstance)
        {
            Category category = familyInstance.Category;

            if (category.Id == new ElementId(BuiltInCategory.OST_Mass))
            {
                massInstance = familyInstance;
                return true;
            }

            if (category.Id == new ElementId(BuiltInCategory.OST_MassForm))
            {
                massInstance = familyInstance;
                return true;
            }
        }

        massInstance = null;
        return false;
    }

    private static Level GetBaseLevel(Document doc)
    {
        const double epsilon = 1E-3;
        double tolerance = UnitManager.MmToFoot(1000);
        ParameterValueProvider provider = new(new ElementId(BuiltInParameter.LEVEL_ELEV));

        FilterNumericGreaterOrEqual greaterEvaluator = new();
        FilterDoubleRule lowerRule = new(provider, greaterEvaluator, -tolerance, epsilon);
        ElementParameterFilter lowerFilter = new(lowerRule);

        FilterNumericLessOrEqual lessEvaluator = new();
        FilterDoubleRule upperRule = new(provider, lessEvaluator, tolerance, epsilon);
        ElementParameterFilter upperFilter = new(upperRule);

        LogicalAndFilter rangeFilter = new(lowerFilter, upperFilter);

        Level baseLevel = new FilteredElementCollector(doc)
            .OfClass(typeof(Level))
            .WherePasses(rangeFilter).Cast<Level>()
            .OrderBy(l => Math.Abs(l.ProjectElevation))
            .FirstOrDefault();

        ArgumentNullException.ThrowIfNull(baseLevel, "Не определен базовый уровень.");

        return baseLevel;
    }

    private static void EnsureLandAreaGlobalParameter(Document doc)
    {
        const string landAreaParameterName = "Площадь земельного участка";

        GlobalParameter globalParameter = GlobalParameterHelper.GetOrCreateGlobalParameter(doc, landAreaParameterName, SpecTypeId.Area, 0);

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



}

