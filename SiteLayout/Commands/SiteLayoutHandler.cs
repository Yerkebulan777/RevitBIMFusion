using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using CommonUtils.Commands;
using CommonUtils.UI;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using SiteLayout.Models;
using SiteLayout.Services;
using SiteLayout.Views;

namespace SiteLayout.Commands;

public sealed class SiteLayoutHandler(
    ILogger<SiteLayoutHandler> logger,
    MassCreationService massCreationService,
    SiteLayoutParametersWindow window) : ICommandHandler
{
    private readonly ILogger<SiteLayoutHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    private readonly MassCreationService _massCreationService = massCreationService ?? throw new ArgumentNullException(nameof(massCreationService));
    private readonly SiteLayoutParametersWindow _window = window ?? throw new ArgumentNullException(nameof(window));

    public CommandResult Execute(CommandContext context)
    {
        UIDocument? uidoc = context.UiDocument;
        Document? doc = uidoc?.Document;

        if (doc is null)
        {
            return CommandResult.Failed("Document is null");
        }

        try
        {
            SiteLayoutParameters savedParams = SettingsService.LoadLastParameters();
            _window.ViewModel.LoadParameters(savedParams);
            _window.SetOwnerWindow();

            if (_window.ShowDialog() != true)
            {
                return CommandResult.Cancelled();
            }

            SiteLayoutParameters parameters = _window.ViewModel.GetParameters();
            SettingsService.SaveParameters(parameters);

            IList<Curve>? curves = SelectBoundaryLines(uidoc!);

            if (curves == null || curves.Count == 0)
            {
                _logger.LogWarning("No boundary lines selected");
                return CommandResult.Cancelled("Линии не выбраны");
            }

            _logger.LogInformation("Selected {CurveCount} boundary lines", curves.Count);

            Level baseLevel = GetBaseLevel(doc);
            _logger.LogInformation("Base level: {LevelName}", baseLevel.Name);

            EnsureLandAreaGlobalParameter(doc);

            View activeView = uidoc!.ActiveView;
            FamilyInstance? massInstance = _massCreationService.CreateSiteLayoutMass(doc, curves, parameters, baseLevel, activeView);

            _logger.LogInformation("Mass created successfully. ID={MassId}", massInstance?.Id);
            return CommandResult.Succeeded();
        }
        finally
        {
            if (uidoc?.Application is UIApplication uiapp)
            {
                PressShowMassButton(uiapp);
            }
        }
    }

    private static void EnsureLandAreaGlobalParameter(Document doc)
    {
        const string landAreaParameterName = "Площадь земельного участка";
        const double defaultAreaSqm = 0.0;

        ElementId existingId = GlobalParametersManager.FindByName(doc, landAreaParameterName);
        double? defaultValueInternal = existingId == ElementId.InvalidElementId
            ? UnitUtils.ConvertToInternalUnits(defaultAreaSqm, UnitTypeId.SquareMeters)
            : null;

        _ = GlobalParameterHelper.GetOrCreateGlobalParameter(doc, landAreaParameterName, SpecTypeId.Area, defaultValueInternal);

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

    private static IList<Curve>? SelectBoundaryLines(UIDocument uiDoc)
    {
        Selection selection = uiDoc.Selection;
        List<Curve> curves = [];

        try
        {
            IList<Reference> selectedRefs = selection.PickObjects(ObjectType.Element, new LineSelectionFilter(), "Выберите линии для границы Mass");

            foreach (Reference? reference in selectedRefs)
            {
                Element element = uiDoc.Document.GetElement(reference!);
                if (element is CurveElement curveElement)
                {
                    curves.Add(curveElement.GeometryCurve);
                }
                else if (element is ModelCurve modelCurve)
                {
                    curves.Add(modelCurve.GeometryCurve);
                }
            }
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            return null;
        }

        return curves;
    }

    private static Level GetBaseLevel(Document doc)
    {
        return new FilteredElementCollector(doc)
            .OfClass(typeof(Level))
            .Cast<Level>()
            .OrderBy(l => l.Elevation)
            .FirstOrDefault()!;
    }

    private sealed class LineSelectionFilter : ISelectionFilter
    {
        public bool AllowElement(Element elem)
        {
            return elem is CurveElement or ModelCurve;
        }

        public bool AllowReference(Reference reference, XYZ position)
        {
            return false;
        }
    }
}
