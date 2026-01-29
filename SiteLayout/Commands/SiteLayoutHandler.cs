using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Toolkit;
using RevitUtils.Helpers;
using SiteLayout.Models;
using SiteLayout.Services;
using SiteLayout.Views;

namespace SiteLayout.Commands;

public sealed class SiteLayoutHandler(ILogger<SiteLayoutHandler> logger, MassCreationService massService) : ICommandHandler
{
    private readonly ILogger<SiteLayoutHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    private readonly MassCreationService _service = massService ?? throw new ArgumentNullException(nameof(massService));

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

            if (TryGetSelection(uidoc, out FamilyInstance? selectedMass, out IList<Curve>? сurves, out message))
            {
                Level baseLevel = LevelHelper.GetBaseLevel(doc);

                if (selectedMass is FamilyInstance existingMass)
                {
                    SiteLayoutParameters? extractedParams = ExtractParametersFromMass(existingMass);

                    if (extractedParams is not null)
                    {
                        double footprintAreaSqM = CalculateMassFootprintAreaSqM(existingMass);

                        if (footprintAreaSqM > 0.0)
                        {
                            extractedParams.TotalBuildingArea = footprintAreaSqM;
                        }
                    }

                    if (ShowParametersWindow(extractedParams, isLocked: true, out SiteLayoutParameters? resultParameters))
                    {
                        _service.ApplySiteLayoutToExistingMass(doc, existingMass, resultParameters!, activeView);
                        BindLandAreaGlobalParameter(doc, existingMass);
                        _logger.LogInformation("Applied to existing mass. ID={MassId}", existingMass?.Id);
                        SettingsService.SaveParameters(resultParameters!);
                    }
                }

                if (сurves is IList<Curve> curveList && curveList.Count > 3)
                {
                    SiteLayoutParameters savedParams = SettingsService.LoadLastParameters();
                    double floorAreaSqFt = GeometryHelper.CalculatePolygonArea(curveList);
                    savedParams.TotalBuildingArea = UnitManager.FootSqToMeterSq(floorAreaSqFt);

                    if (ShowParametersWindow(savedParams, isLocked: false, out SiteLayoutParameters? resultParameters))
                    {
                        FamilyInstance? createdMass = _service.CreateMass(doc, curveList, resultParameters!, baseLevel!, activeView);

                        if (createdMass is not null)
                        {
                            BindLandAreaGlobalParameter(doc, createdMass);
                        }

                        _logger.LogInformation("Mass created successfully. ID={MassId}", createdMass?.Id);
                        SettingsService.SaveParameters(resultParameters!);
                    }
                }

                return Result.Succeeded;
            }

            _logger.LogWarning("Invalid selection: {SelectionMessage}", message);
            return Result.Cancelled;
        }
        finally
        {
            Context.RestoreFailures();
            MassVisibilityHelper.EnableMassVisibility(activeView);
            MassVisibilityHelper.PressShowMassButton(uiapp);
        }
    }

    private static double CalculateMassFootprintAreaSqM(FamilyInstance massInstance)
    {
        Options options = new()
        {
            ComputeReferences = false,
            DetailLevel = ViewDetailLevel.Fine
        };

        GeometryElement? geometry = massInstance.get_Geometry(options);

        if (geometry is null)
        {
            return 0.0;
        }

        double maxAreaSqFt = 0.0;

        foreach (GeometryObject geometryObject in geometry)
        {
            CollectMaxHorizontalFaceArea(geometryObject, ref maxAreaSqFt);
        }

        return UnitManager.FootSqToMeterSq(maxAreaSqFt);
    }

    private static void CollectMaxHorizontalFaceArea(GeometryObject geometryObject, ref double maxAreaSqFt)
    {
        switch (geometryObject)
        {
            case GeometryInstance geometryInstance:
                foreach (GeometryObject instanceObject in geometryInstance.GetInstanceGeometry())
                {
                    CollectMaxHorizontalFaceArea(instanceObject, ref maxAreaSqFt);
                }
                break;
            case Solid solid when solid.Faces.Size > 0:
                foreach (Face face in solid.Faces)
                {
                    if (face is PlanarFace planarFace && Math.Abs(planarFace.FaceNormal.Z) > 0.999)
                    {
                        if (planarFace.Area > maxAreaSqFt)
                        {
                            maxAreaSqFt = planarFace.Area;
                        }
                    }
                }
                break;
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


    private void EnsureLandAreaGlobalParameter(Document doc)
    {
        const string landAreaParameterName = "Площадь земельного участка";

        GlobalParameter? globalParameter = GlobalParameterHelper.GetOrCreateGlobalParameter(doc, landAreaParameterName, SpecTypeId.Area);

        _logger.LogDebug("Ensured global parameter '{ParameterName}' exists.", globalParameter?.Name);
    }


    private void BindLandAreaGlobalParameter(Document doc, FamilyInstance massInstance)
    {
        const string globalParamName = "Площадь земельного участка";
        const string familyParamName = "Площадь участка";

        GlobalParameter? globalParam = GlobalParameterHelper.GetOrCreateGlobalParameter(doc, globalParamName, SpecTypeId.Area);

        if (globalParam is null)
        {
            _logger.LogWarning("Failed to create global parameter '{ParamName}'", globalParamName);
            return;
        }

        FamilySymbol familySymbol = massInstance.Symbol;
        Parameter? landAreaParam = familySymbol.LookupParameter(familyParamName);

        if (landAreaParam is null)
        {
            _logger.LogWarning("Family parameter '{ParamName}' not found", familyParamName);
            return;
        }

        using Transaction t = new(doc, "Связь глобального параметра");
        _ = t.Start();

        bool success = GlobalParameterHelper.AssociateParameterWithGlobal(landAreaParam, globalParam.Id);

        if (success)
        {
            _logger.LogInformation("Bound global parameter '{GlobalParam}' to family parameter '{FamilyParam}'", globalParamName, familyParamName);
        }
        else
        {
            _logger.LogWarning("Failed to bind global parameter '{GlobalParam}' to family parameter '{FamilyParam}'", globalParamName, familyParamName);
        }

        _ = t.Commit();
    }


    private static SiteLayoutParameters? ExtractParametersFromMass(FamilyInstance massInstance)
    {
        Parameter? landArea = ParameterHelper.GetInstanceOrTypeParameter(massInstance, "Площадь участка");
        Parameter? totalFloorsParam = ParameterHelper.GetInstanceOrTypeParameter(massInstance, "Этажность");
        Parameter? parapetParam = ParameterHelper.GetInstanceOrTypeParameter(massInstance, "Высота парапета");
        Parameter? firstFloorParam = ParameterHelper.GetInstanceOrTypeParameter(massInstance, "Высота 1 этаж");
        Parameter? typicalFloorParam = ParameterHelper.GetInstanceOrTypeParameter(massInstance, "Высота типовой этаж");
        Parameter? totalBuildingArea = ParameterHelper.GetInstanceOrTypeParameter(massInstance, "Общая площадь здания");

        ArgumentNullException.ThrowIfNull(landArea, "Параметр 'Площадь участка' не найден.");
        ArgumentNullException.ThrowIfNull(totalFloorsParam, "Параметр 'Этажность' не найден.");
        ArgumentNullException.ThrowIfNull(parapetParam, "Параметр 'Высота парапета' не найден.");
        ArgumentNullException.ThrowIfNull(firstFloorParam, "Параметр 'Высота 1 этаж' не найден.");
        ArgumentNullException.ThrowIfNull(typicalFloorParam, "Параметр 'Высота типовой этаж' не найден.");
        ArgumentNullException.ThrowIfNull(totalBuildingArea, "Параметр 'Общая площадь здания' не найден.");

        return new SiteLayoutParameters
        {
            TotalFloorsCount = totalFloorsParam.AsInteger(),
            ParapetHeightMm = UnitManager.FootToMm(parapetParam.AsDouble()),
            FirstFloorHeightMm = UnitManager.FootToMm(firstFloorParam.AsDouble()),
            TypicalFloorHeightMm = UnitManager.FootToMm(typicalFloorParam.AsDouble()),
            TotalBuildingArea = UnitManager.FootSqToMeterSq(totalBuildingArea.AsDouble()),
        };
    }

    private bool ShowParametersWindow(SiteLayoutParameters? parameters, bool isLocked, out SiteLayoutParameters? result)
    {
        result = null;
        bool dialogResult = false;

        if (parameters is null || ServiceProviderAccessor.Services is null)
        {
            throw new InvalidOperationException("Параметры не найдены или DI контейнер не инициализирован");
        }

        SiteLayoutParametersWindow window = ServiceProviderAccessor.Services.GetRequiredService<SiteLayoutParametersWindow>();

        window.ViewModel.LoadParameters(parameters);
        window.ViewModel.IsLocked = isLocked;

        if (true == window.ShowDialog())
        {
            result = window.ViewModel.GetParameters();
            dialogResult = result is not null;
        }

        return dialogResult;
    }


}
