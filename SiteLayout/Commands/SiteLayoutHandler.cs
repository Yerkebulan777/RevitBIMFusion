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
using System.Globalization;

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

        FamilyInstance? instanceMass = null;
        SiteLayoutParameters? resultParameters = null;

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
                    SiteLayoutParameters? existingParams = GetParametersFromMass(existingMass);

                    if (ShowParametersWindow(existingParams, isLocked: false, out resultParameters))
                    {
                        _service.ApplySiteLayoutToExistingMass(doc, existingMass, resultParameters!, activeView);
                        _logger.LogInformation("Applied to existing mass. ID={MassId}", existingMass?.Id);
                        SettingsService.SaveParameters(resultParameters!);
                        instanceMass = existingMass;
                    }
                }

                if (сurves is IList<Curve> curveList && curveList.Count > 3)
                {
                    SiteLayoutParameters? loadedParams = SettingsService.LoadLastParameters();

                    if (ShowParametersWindow(loadedParams, isLocked: false, out resultParameters))
                    {
                        FamilyInstance? createdMass = _service.CreateMass(doc, curveList, resultParameters!, baseLevel!, activeView);
                        _logger.LogInformation("Mass created successfully. ID={MassId}", createdMass?.Id);
                        SettingsService.SaveParameters(resultParameters!);
                        instanceMass = createdMass;
                    }
                }
                else if (instanceMass is not null && resultParameters is not null)
                {
                    double footprintArea = UnitManager.FootSqToMeterSq(CalculateMassArea(instanceMass));
                    resultParameters.TotalBuildingAreaMeterSq = footprintArea;
                    ApplyParametersToMass(doc, instanceMass, resultParameters);
                    BindLandAreaGlobalParameter(doc, instanceMass);
                    UpdateMassTypeName(instanceMass, activeView);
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

    private static double CalculateMassArea(FamilyInstance massInstance)
    {
        double maxAreaSqFt = 0.0;

        Options options = new()
        {
            ComputeReferences = false,
            DetailLevel = ViewDetailLevel.Fine
        };

        GeometryElement? geometry = massInstance.get_Geometry(options);

        if (geometry is not null && geometry.IsElementGeometry)
        {
            foreach (GeometryObject geometryObject in geometry)
            {
                GeometryHelper.GetHorizontalFaceArea(geometryObject, ref maxAreaSqFt);
            }
        }

        return maxAreaSqFt;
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

        Parameter? landAreaParam = ParameterHelper.GetInstanceOrTypeParameter(massInstance, familyParamName);

        GlobalParameter? globalParam = GlobalParameterHelper.GetOrCreateGlobalParameter(doc, globalParamName, SpecTypeId.Area);

        ArgumentNullException.ThrowIfNull(globalParam, $"Параметр '{globalParamName}' не найден.");
        ArgumentNullException.ThrowIfNull(landAreaParam, $"Параметр '{familyParamName}' не найден.");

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


    private static SiteLayoutParameters? GetParametersFromMass(FamilyInstance massInstance)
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
            TotalBuildingAreaMeterSq = UnitManager.FootSqToMeterSq(totalBuildingArea.AsDouble()),
        };
    }

    private static void ApplyParametersToMass(Document doc, FamilyInstance massInstance, SiteLayoutParameters parameters)
    {
        using Transaction transaction = new(doc, "Обновить параметры формы");
        _ = transaction.Start();

        ParameterHelper.SetInstanceOrTypeParameterValue(massInstance, "Этажность", parameters.TotalFloorsCount, StorageType.Integer);
        ParameterHelper.SetInstanceOrTypeParameterValue(massInstance, "Высота парапета", UnitManager.MmToFoot(parameters.ParapetHeightMm), StorageType.Double);
        ParameterHelper.SetInstanceOrTypeParameterValue(massInstance, "Высота 1 этаж", UnitManager.MmToFoot(parameters.FirstFloorHeightMm), StorageType.Double);
        ParameterHelper.SetInstanceOrTypeParameterValue(massInstance, "Высота типовой этаж", UnitManager.MmToFoot(parameters.TypicalFloorHeightMm), StorageType.Double);
        ParameterHelper.SetInstanceOrTypeParameterValue(massInstance, "Общая площадь здания", UnitManager.MeterSqToFootSq(parameters.TotalBuildingAreaMeterSq), StorageType.Double);

        _ = transaction.Commit();
    }

    private static void UpdateMassTypeName(FamilyInstance massInstance, View? view)
    {
        BoundingBoxXYZ? boundingBox = massInstance.get_BoundingBox(view);

        if (boundingBox is null)
        {
            return;
        }

        double sizeX = Math.Abs(boundingBox.Max.X - boundingBox.Min.X);
        double sizeY = Math.Abs(boundingBox.Max.Y - boundingBox.Min.Y);
        double sizeZ = Math.Abs(boundingBox.Max.Z - boundingBox.Min.Z);

        string familyName = massInstance.Symbol?.FamilyName ?? massInstance.Symbol?.Family?.Name ?? massInstance.Name;
        string typeName = string.Format(CultureInfo.InvariantCulture, "{0} {1}x{2}x{3}м",
            familyName,
            FormatDimension(sizeX),
            FormatDimension(sizeY),
            FormatDimension(sizeZ));

        massInstance.SetTypeName(typeName);
    }

    private static string FormatDimension(double length)
    {
        return UnitManager.FootToMt(length).ToString("0.###", CultureInfo.InvariantCulture);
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
