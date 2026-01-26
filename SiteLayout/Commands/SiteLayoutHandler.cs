using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using CommonUtils.Commands;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using SiteLayout.Models;
using SiteLayout.Services;
using SiteLayout.Views;

namespace SiteLayout.Commands;

public sealed class SiteLayoutHandler(ILogger<SiteLayoutHandler> logger, SiteLayoutParametersWindow window) : ICommandHandler
{
    private readonly ILogger<SiteLayoutHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    private readonly SiteLayoutParametersWindow _window = window ?? throw new ArgumentNullException(nameof(window));

    public CommandResult Execute(CommandContext context)
    {
        UIDocument? uiDoc = CommandContext.UiApplication.ActiveUIDocument;

        if (uiDoc is null)
        {
            return CommandResult.Failed("Document is null");
        }

        Document? doc = uiDoc.Document;

        if (doc is null)
        {
            return CommandResult.Failed("Document is null");
        }

        try
        {
            SelectionSnapshot selection = AnalyzeSelection(uiDoc);

            if (selection.Kind == SelectionKind.Invalid)
            {
                string message = selection.ErrorMessage ?? "Unsupported selection.";
                ShowSelectionError(message);
                _logger.LogWarning("Unsupported selection. {Reason}", message);
                return CommandResult.Cancelled(message);
            }

            SiteLayoutParameters? parameters = GetParametersFromDialog();

            if (parameters is null)
            {
                return CommandResult.Cancelled();
            }

            EnsureLandAreaGlobalParameter(doc);

            return selection.Kind switch
            {
                SelectionKind.MassForm => ApplyParametersToSelectedMass(doc, uiDoc, selection.MassInstance!, parameters),
                SelectionKind.BoundaryLines => CreateMassFromCurves(doc, uiDoc, selection.Curves!, parameters),
                _ => CreateMassFromPickedCurves(doc, uiDoc, parameters)
            };
        }
        finally
        {
            if (uiDoc?.Application is UIApplication uiapp)
            {
                PressShowMassButton(uiapp);
            }
        }
    }

    private SiteLayoutParameters? GetParametersFromDialog()
    {
        SiteLayoutParameters savedParams = SettingsService.LoadLastParameters();
        _window.ViewModel.LoadParameters(savedParams);
        _window.SetOwnerWindow();

        if (_window.ShowDialog() != true)
        {
            return null;
        }

        SiteLayoutParameters parameters = _window.ViewModel.GetParameters();
        SettingsService.SaveParameters(parameters);

        return parameters;
    }

    private CommandResult CreateMassFromPickedCurves(Document doc, UIDocument uiDoc, SiteLayoutParameters parameters)
    {
        IList<Curve>? curves = SelectBoundaryLines(uiDoc);

        if (curves == null || curves.Count == 0)
        {
            const string message = "Линии не выбраны";
            ShowSelectionError(message);
            _logger.LogWarning("No boundary lines selected");
            return CommandResult.Cancelled(message);
        }

        return CreateMassFromCurves(doc, uiDoc, curves, parameters);
    }

    private CommandResult CreateMassFromCurves(Document doc, UIDocument uiDoc, IList<Curve> curves, SiteLayoutParameters parameters)
    {
        _logger.LogInformation("Selected {CurveCount} boundary lines", curves.Count);

        Level baseLevel = GetBaseLevel(doc);
        _logger.LogInformation("Base level: {LevelName}", baseLevel.Name);

        View activeView = uiDoc.ActiveView;
        FamilyInstance? massInstance = MassCreationService.CreateSiteLayoutMass(doc, curves, parameters, baseLevel, activeView);

        _logger.LogInformation("Mass created successfully. ID={MassId}", massInstance?.Id);
        return CommandResult.Succeeded();
    }

    private CommandResult ApplyParametersToSelectedMass(Document doc, UIDocument uiDoc, FamilyInstance massInstance, SiteLayoutParameters parameters)
    {
        _logger.LogInformation("Selected mass instance. ID={MassId}", massInstance.Id);

        View activeView = uiDoc.ActiveView;
        MassCreationService.ApplySiteLayoutToExistingMass(doc, massInstance, parameters, activeView);

        _logger.LogInformation("Mass updated successfully. ID={MassId}", massInstance.Id);
        return CommandResult.Succeeded();
    }

    private static SelectionSnapshot AnalyzeSelection(UIDocument uiDoc)
    {
        ICollection<ElementId> selectedIds = uiDoc.Selection.GetElementIds();

        if (selectedIds.Count == 0)
        {
            return SelectionSnapshot.None();
        }

        List<Curve> curves = [];
        List<FamilyInstance> masses = [];

        foreach (ElementId id in selectedIds)
        {
            Element? element = uiDoc.Document.GetElement(id);

            if (element is null)
            {
                continue;
            }

            if (TryGetBoundaryCurve(element, out Curve curve))
            {
                curves.Add(curve);
                continue;
            }

            if (TryGetMassInstance(element, out FamilyInstance massInstance))
            {
                masses.Add(massInstance);
                continue;
            }

        }

        if (curves.Count > 0)
        {
            return SelectionSnapshot.BoundaryLines(curves);
        }

        if (masses.Count == 1)
        {
            return SelectionSnapshot.MassForm(masses[0]);
        }

        if (masses.Count > 1)
        {
            return SelectionSnapshot.Invalid("Выберите только одну форму.");
        }

        return SelectionSnapshot.Invalid("Выберите линии границы или одну форму.");
    }

    private static void ShowSelectionError(string message)
    {
        DialogHelper.ShowError("SiteLayout", message);
    }

    private static bool TryGetBoundaryCurve(Element element, out Curve curve)
    {
        curve = null!;

        if (element is CurveElement curveElement && curveElement.GeometryCurve is not null)
        {
            curve = curveElement.GeometryCurve;
            return true;
        }

        return false;
    }

    private static bool TryGetMassInstance(Element element, out FamilyInstance massInstance)
    {
        if (element is FamilyInstance instance
            && instance.Category?.Id.IntegerValue is (int)BuiltInCategory.OST_Mass or (int)BuiltInCategory.OST_MassForm)
        {
            massInstance = instance;
            return true;
        }

        massInstance = null!;
        return false;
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

        try
        {
            IList<Reference> selectedRefs = selection.PickObjects(
                ObjectType.Element,
                new BoundaryLineSelectionFilter(),
                "Выберите линии для границы Mass");

            return ExtractCurves(uiDoc.Document, selectedRefs);
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            return null;
        }
    }

    private static List<Curve> ExtractCurves(Document doc, IEnumerable<Reference> references)
    {
        List<Curve> curves = [];

        foreach (Reference reference in references)
        {
            Element? element = doc.GetElement(reference);

            if (element is not null && TryGetBoundaryCurve(element, out Curve curve))
            {
                curves.Add(curve);
            }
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

    private sealed class BoundaryLineSelectionFilter : ISelectionFilter
    {
        public bool AllowElement(Element elem)
        {
            return elem is CurveElement;
        }

        public bool AllowReference(Reference reference, XYZ position)
        {
            return false;
        }
    }

    private sealed record SelectionSnapshot(
        SelectionKind Kind,
        IList<Curve>? Curves = null,
        FamilyInstance? MassInstance = null,
        string? ErrorMessage = null)
    {
        public static SelectionSnapshot None() => new(SelectionKind.None);

        public static SelectionSnapshot BoundaryLines(IList<Curve> curves) =>
            new(SelectionKind.BoundaryLines, Curves: curves);

        public static SelectionSnapshot MassForm(FamilyInstance massInstance) =>
            new(SelectionKind.MassForm, MassInstance: massInstance);

        public static SelectionSnapshot Invalid(string errorMessage) =>
            new(SelectionKind.Invalid, ErrorMessage: errorMessage);
    }

    private enum SelectionKind
    {
        None,
        BoundaryLines,
        MassForm,
        Invalid
    }
}
