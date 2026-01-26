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
using RevitCommandId = Autodesk.Revit.UI.RevitCommandId;

namespace SiteLayout.Commands;

public sealed class SiteLayoutHandler(ILogger<SiteLayoutHandler> logger, SiteLayoutParametersWindow window) : ICommandHandler
{
    private readonly ILogger<SiteLayoutHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    private readonly SiteLayoutParametersWindow _window = window ?? throw new ArgumentNullException(nameof(window));

    public Result Execute(CommandContext context, out string message)
    {
        message = string.Empty;
        UIDocument? uiDoc = CommandContext.UiApplication.ActiveUIDocument;
        Document? doc = uiDoc?.Document;

        if (doc is null)
        {
            message = "Document is null";
            return Result.Failed;
        }

        try
        {
            SelectionSnapshot selection = AnalyzeSelection(uiDoc!);

            if (selection.Kind == SelectionKind.Invalid)
            {
                message = selection.ErrorMessage ?? "Unsupported selection.";
                ShowSelectionError(message);
                _logger.LogWarning("Unsupported selection. {Reason}", message);
                return Result.Cancelled;
            }

            SiteLayoutParameters? parameters = GetParametersFromDialog();

            if (parameters is null)
            {
                return Result.Cancelled;
            }

            EnsureLandAreaGlobalParameter(doc);

            bool success = selection.Kind switch
            {
                SelectionKind.MassForm => ApplyParametersToSelectedMass(doc, uiDoc!, selection.MassInstance!, parameters),
                SelectionKind.BoundaryLines => CreateMassFromCurves(doc, uiDoc!, selection.Curves!, parameters),
                _ => CreateMassFromPickedCurves(doc, uiDoc!, parameters)
            };

            return success ? Result.Succeeded : Result.Cancelled;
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

    private bool CreateMassFromPickedCurves(Document doc, UIDocument uiDoc, SiteLayoutParameters parameters)
    {
        IList<Curve>? curves = SelectBoundaryLines(uiDoc);

        if (curves == null || curves.Count == 0)
        {
            ShowSelectionError("Линии не выбраны");
            _logger.LogWarning("No boundary lines selected");
            return false;
        }

        return CreateMassFromCurves(doc, uiDoc, curves, parameters);
    }

    private bool CreateMassFromCurves(Document doc, UIDocument uiDoc, IList<Curve> curves, SiteLayoutParameters parameters)
    {
        _logger.LogInformation("Selected {CurveCount} boundary lines", curves.Count);

        Level baseLevel = GetBaseLevel(doc);
        _logger.LogInformation("Base level: {LevelName}", baseLevel.Name);

        FamilyInstance? massInstance = MassCreationService.CreateSiteLayoutMass(doc, curves, parameters, baseLevel, uiDoc.ActiveView);
        _logger.LogInformation("Mass created successfully. ID={MassId}", massInstance?.Id);

        return massInstance is not null;
    }

    private bool ApplyParametersToSelectedMass(Document doc, UIDocument uiDoc, FamilyInstance massInstance, SiteLayoutParameters parameters)
    {
        _logger.LogInformation("Selected mass instance. ID={MassId}", massInstance.Id);

        MassCreationService.ApplySiteLayoutToExistingMass(doc, massInstance, parameters, uiDoc.ActiveView);
        _logger.LogInformation("Mass updated successfully. ID={MassId}", massInstance.Id);

        return true;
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

        return masses.Count > 1
            ? SelectionSnapshot.Invalid("Выберите только одну форму.")
            : SelectionSnapshot.Invalid("Выберите линии границы или одну форму.");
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
        public static SelectionSnapshot None()
        {
            return new(SelectionKind.None);
        }

        public static SelectionSnapshot BoundaryLines(IList<Curve> curves)
        {
            return new(SelectionKind.BoundaryLines, Curves: curves);
        }

        public static SelectionSnapshot MassForm(FamilyInstance massInstance)
        {
            return new(SelectionKind.MassForm, MassInstance: massInstance);
        }

        public static SelectionSnapshot Invalid(string errorMessage)
        {
            return new(SelectionKind.Invalid, ErrorMessage: errorMessage);
        }
    }

    private enum SelectionKind
    {
        None,
        BoundaryLines,
        MassForm,
        Invalid
    }
}
